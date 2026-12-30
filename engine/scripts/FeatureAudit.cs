using Godot;
using System;
using System.Collections.Generic;
using System.Reflection;

namespace ApexOverflowNative;

/// <summary>
/// 纯逻辑功能验收：飞坡/路块氮气加速、道具模式规划、AI 陪跑极速与更激进走线。
/// 不构造 RaceWorld、不依赖玩家真实设置，可在 headless --selftest 中快速回归。
/// </summary>
public static class FeatureAudit
{
    private const float Dt = 1f / 60f;

    public static string RunProbe()
    {
        var failures = new List<string>();
        void Check(bool condition, string name)
        {
            if (!condition) failures.Add(name);
        }

        TrackDef def = GameData.Tracks[0];
        var route = new TrackRoute(def);
        VehicleDef vehicle = GameData.Vehicles[0];
        float straightS = FindStraightS(route, 420f, 150f, route.Length - 700f);

        // ── 1. 飞坡：落地后 5 秒完整氮气加速，到期消失 ──
        {
            var jumper = new VehiclePhysics(vehicle, route);
            jumper.ResetAt(straightS, true, VehiclePhysics.LaneOffset);
            var ramp = new RouteJumpRamp
            {
                S = straightS + 16f,
                Length = 12f,
                Lateral = VehiclePhysics.LaneOffset,
                HalfWidth = 2.6f,
                Height = 1.45f,
                Label = "audit-ramp",
            };
            jumper.SetJumpRamps(new[] { ramp });
            bool landed = false;
            var throttle = new DriveInput { Throttle = 1f };
            for (int step = 0; step < 60 * 26 && !landed; step++)
            {
                jumper.Update(Dt, throttle);
                if (jumper.JumpLandings > 0) landed = true;
            }
            Check(landed, "jump-landed");
            Check(jumper.JumpBoostActive, "jump-active-on-landing");
            Check(jumper.AssistNitroActive && jumper.NitroActive, "jump-nitro-active-on-landing");
            Check(jumper.JumpBoostRemaining > 4.94f && jumper.JumpBoostRemaining <= 5.001f, "jump-duration-5s");
            int boostSteps = 0;
            float peakEnvelope = 0f;
            float peakAccel = 0f;
            while (jumper.JumpBoostActive && boostSteps < 420)
            {
                jumper.Update(Dt, throttle);
                peakEnvelope = Mathf.Max(peakEnvelope, jumper.AssistNitroEnvelope);
                peakAccel = Mathf.Max(peakAccel, jumper.ActiveNitroAccel);
                boostSteps++;
            }
            Check(!jumper.JumpBoostActive, "jump-expired");
            Check(boostSteps >= 290 && boostSteps <= 306, "jump-expiry-steps");
            Check(peakEnvelope > 0.92f && peakEnvelope <= 1.001f, "jump-full-nitro-envelope");
            Check(peakAccel > jumper.NitroBoostAccel * 0.92f, "jump-nitro-accel");
            Check(!jumper.AssistNitroActive && !jumper.NitroActive && jumper.NitroEnvelope <= 0.002f, "jump-nitro-restored");
            GD.Print($"[FeatureAudit] jump landed={landed} steps={boostSteps} peakEnv={peakEnvelope:0.000} peakAccel={peakAccel:0.00} activeAfter={jumper.JumpBoostActive}");
        }

        // ── 2. 加速路块：压过 6 秒完整氮气加速，离开后到期 ──
        {
            var driver = new VehiclePhysics(vehicle, route);
            driver.ResetAt(straightS, true, VehiclePhysics.LaneOffset);
            var pad = new RouteSpeedPad
            {
                S = straightS + 8f,
                Length = 8f,
                Lateral = VehiclePhysics.LaneOffset,
                HalfWidth = 3.2f,
                Duration = 6f,
                Label = "audit-pad",
            };
            driver.SetSpeedPads(new[] { pad });
            var throttle = new DriveInput { Throttle = 1f };
            bool triggered = false;
            for (int step = 0; step < 60 * 15 && !triggered; step++)
            {
                driver.Update(Dt, throttle);
                if (driver.SpeedPadTriggers > 0) triggered = true;
            }
            Check(triggered && driver.SpeedPadTriggers == 1, "pad-triggered-once");
            Check(driver.SpeedPadActive, "pad-active-on-trigger");
            Check(driver.AssistNitroActive && driver.NitroActive, "pad-nitro-active-on-trigger");
            Check(driver.SpeedPadRemaining > 5.94f && driver.SpeedPadRemaining <= 6.001f, "pad-duration-6s");
            int padSteps = 0;
            float peakEnvelope = 0f;
            float peakAccel = 0f;
            while (driver.SpeedPadActive && padSteps < 480)
            {
                driver.Update(Dt, throttle);
                peakEnvelope = Mathf.Max(peakEnvelope, driver.AssistNitroEnvelope);
                peakAccel = Mathf.Max(peakAccel, driver.ActiveNitroAccel);
                padSteps++;
            }
            Check(!driver.SpeedPadActive, "pad-expired");
            Check(padSteps >= 350 && padSteps <= 366, "pad-expiry-steps");
            Check(peakEnvelope > 0.92f && peakEnvelope <= 1.001f, "pad-full-nitro-envelope");
            Check(peakAccel > driver.NitroBoostAccel * 0.92f, "pad-nitro-accel");
            Check(!driver.AssistNitroActive && !driver.NitroActive && driver.NitroEnvelope <= 0.002f, "pad-nitro-restored");
            GD.Print($"[FeatureAudit] pad triggered={triggered} count={driver.SpeedPadTriggers} steps={padSteps} peakEnv={peakEnvelope:0.000} peakAccel={peakAccel:0.00} activeAfter={driver.SpeedPadActive}");
        }

        // ── 3. 飞坡与路块同时生效：共用一条氮气推力，不双倍叠加 ──
        {
            var both = new VehiclePhysics(vehicle, route);
            SetPrivateFloat(both, "_jumpBoostRemaining", 4.5f);
            SetPrivateFloat(both, "_speedPadBoostRemaining", 3.5f);
            float envelope = both.AssistNitroEnvelope;
            float accel = both.ActiveNitroAccel;
            Check(both.JumpBoostActive && both.SpeedPadActive, "both-active");
            Check(Mathf.Abs(both.AssistNitroRemaining - 4.5f) < 0.001f, "both-longest-timer");
            Check(envelope > 0.99f && envelope <= 1.001f, "both-max-not-stacked");
            Check(Mathf.Abs(accel - both.NitroBoostAccel * envelope) < 0.001f, "both-single-thrust");
            GD.Print($"[FeatureAudit] combined envelope={envelope:0.000} accel={accel:0.00} (single nitro channel)");
        }

        // ── 4. 道具模式规划：关闭为 0，开启与飞坡同数量 ──
        {
            bool previousItem = PlayerProfile.ItemModeEnabled;
            string? previousEnv = System.Environment.GetEnvironmentVariable("APEX_ITEM_MODE");
            try
            {
                System.Environment.SetEnvironmentVariable("APEX_ITEM_MODE", null);
                SetItemMode(false);
                List<RouteJumpRamp> ramps = JumpRampKit.PlanAll(route, def);
                List<RouteSpeedPad> offPads = SpeedPadKit.PlanAll(route, def, ramps);
                Check(offPads.Count == 0, "item-mode-off-zero-pads");
                SetItemMode(true);
                List<RouteSpeedPad> onPads = SpeedPadKit.PlanAll(route, def, ramps);
                Check(ramps.Count > 0 && onPads.Count == ramps.Count, "item-mode-same-count-as-ramps");
                bool timed = onPads.Count > 0;
                foreach (RouteSpeedPad pad in onPads)
                {
                    if (Mathf.Abs(pad.Duration - 6f) > 1e-4f)
                        timed = false;
                }
                Check(timed, "item-mode-pad-spec-6s-nitro");
                GD.Print($"[FeatureAudit] itemMode offPads={offPads.Count} onPads={onPads.Count} ramps={ramps.Count}");
            }
            finally
            {
                SetItemMode(previousItem);
                System.Environment.SetEnvironmentVariable("APEX_ITEM_MODE", previousEnv);
            }
        }

        // ── 5. AI 陪跑极速 +0%～+10% 可调且更激进，联机玩家对手保持 1.0 ──
        {
            Check(Mathf.Abs(RaceOpponent.AiTopSpeedMultiplierFor(0.00f) - 1.00f) < 1e-5f, "ai-min-1.00");
            Check(Mathf.Abs(RaceOpponent.AiTopSpeedMultiplierFor(0.10f) - 1.10f) < 1e-5f, "ai-max-1.10");
            Check(Mathf.Abs(RaceOpponent.AiTopSpeedMultiplierFor(-0.05f) - 1.00f) < 1e-5f, "ai-clamp-min");
            Check(Mathf.Abs(RaceOpponent.AiTopSpeedMultiplierFor(0.20f) - 1.10f) < 1e-5f, "ai-clamp-max");
            float configuredBonus = RaceOpponent.ConfiguredAiTopSpeedMultiplier - 1f;
            Check(configuredBonus >= PlayerProfile.AiSpeedBoostMin - 1e-5f
                  && configuredBonus <= PlayerProfile.AiSpeedBoostMax + 1e-5f, "ai-configured-range");
            float configuredMultiplier = RaceOpponent.ConfiguredAiTopSpeedMultiplier;
            float baseSpeed = AutoPilotTopSpeedProbe(route, vehicle, straightS, 1f);
            float aiSpeed = AutoPilotTopSpeedProbe(route, vehicle, straightS, configuredMultiplier);
            float speedRatio = aiSpeed / Mathf.Max(1f, baseSpeed);
            Check(configuredMultiplier == 1f ? Mathf.Abs(speedRatio - 1f) < 0.001f : speedRatio >= 1f && speedRatio < 1.14f, "ai-autopilot-top-speed-boost");
            Check(!RaceOpponent.FairRace || configuredMultiplier == 1f, "rival-zero-boost");
            Check(AiOvertakeTrainer.RewardProbe(), "personal-reward-order");
            var attack = AiStrategies.Get(AiStrategies.Attack);
            Check(attack.CornerAggression >= 1.42f, "attack-corner-aggression");
            Check(attack.NitroAggression >= 0.95f, "attack-nitro-aggression");
            Check(attack.SpeedScale >= 0.98f && attack.RubberBandStrength >= 0.07f, "attack-pursuit-pace");
            bool competitivePack = true;
            foreach (string strategyId in AiStrategies.Ids)
            {
                AiStrategy tuned = AiStrategies.Get(strategyId);
                competitivePack &= tuned.SpeedScale >= 0.90f
                                   && tuned.CornerAggression >= 1.24f
                                   && tuned.NitroAggression >= 0.65f
                                   && tuned.RubberBandStrength >= 0.04f;
            }
            Check(competitivePack, "all-strategies-competitive");
            var trafficProbe = AiTrafficAdvisor.Evaluate(attack, -2.8f, 9f, 42f,
                new[] { new AiTrafficNeighbor(12f, -2.8f, 25f, 0) }, 0.016f);
            Check(trafficProbe.Action == AiTrafficAdvisor.ActionOvertake, "attack-early-overtake");
            Check(Mathf.Abs(trafficProbe.LaneDelta) > 0.075f && trafficProbe.PaceScale >= 0.99f,
                "attack-faster-lane-change");
            var duneTraffic = AiTrafficAdvisor.Evaluate(attack, -2.8f, 9f, 42f,
                new[] { new AiTrafficNeighbor(12f, -2.8f, 25f, 0) }, 0.016f,
                AiTrackTuning.ForTrack("dune-canyon"));
            Check(duneTraffic.Action == AiTrafficAdvisor.ActionOvertake
                  && Mathf.Abs(duneTraffic.LaneDelta) > Mathf.Abs(trafficProbe.LaneDelta),
                "track-tuned-traffic-lane-rate");

            var tunedTrackIds = new HashSet<string>(StringComparer.Ordinal);
            bool allTrackTuningsImprove = true;
            foreach (string trackId in AiTrackTuning.OfficialTrackIds)
            {
                AiTrackTuning trackTune = AiTrackTuning.ForTrack(trackId);
                tunedTrackIds.Add(trackTune.TrackId);
                allTrackTuningsImprove &= trackTune.TrackId == trackId
                    && trackTune.CornerAggressionScale >= 1.03f
                    && trackTune.RubberBandScale >= 1.08f
                    && trackTune.OvertakeWindowScale >= 1.10f
                    && trackTune.LaneRateScale >= 1.06f;
            }
            Check(tunedTrackIds.Count == AiTrackTuning.OfficialTrackIds.Length, "official-track-tunings-distinct");
            Check(allTrackTuningsImprove, "official-track-tunings-competitive");
            AiTrackTuning redwoodTune = AiTrackTuning.ForTrack("redwood-rally");
            AiTrackTuning duneTune = AiTrackTuning.ForTrack("dune-canyon");
            AiTrackTuning cityTune = AiTrackTuning.ForTrack("neon-metropolis");
            AiTrackTuning endlessTune = AiTrackTuning.ForTrack("endless-horizon");
            Check(redwoodTune.LaneWeaveScale < 0.88f && redwoodTune.LookAheadScale < 1f
                  && redwoodTune.StraightLimitScale < 0.95f, "redwood-precision-braking");
            Check(duneTune.SpeedScaleDelta >= 0.02f && duneTune.StraightLimitScale > 1.18f,
                "dune-high-speed-nitro-window");
            Check(cityTune.LaneRateScale > 1.12f && cityTune.OvertakeWindowScale > 1.12f,
                "city-fast-overtake");
            Check(endlessTune.RubberBandScale >= 1.10f && endlessTune.StraightLimitScale >= 1.06f,
                "endless-endurance-pursuit");
            var workshopProbeDef = new TrackDef
            {
                Id = "workshop", Theme = TrackTheme.City, LengthMeters = 23000f, HalfWidth = 10.25f,
            };
            AiTrackTuning workshopTune = AiTrackTuning.ForDef(workshopProbeDef);
            Check(workshopTune.TrackId == "workshop-city"
                  && workshopTune.LaneWeaveScale < cityTune.LaneWeaveScale
                  && workshopTune.RubberBandScale > cityTune.RubberBandScale,
                "workshop-dynamic-adaptation");
            AiStrategy adaptedAttack = attack.AdaptTo(AiTrackTuning.ForTrack("dune-canyon"));
            Check(adaptedAttack.Id == attack.Id && adaptedAttack.CornerAggression > attack.CornerAggression
                  && adaptedAttack.NitroAggression >= attack.NitroAggression
                  && adaptedAttack.RubberBandStrength > attack.RubberBandStrength,
                "track-tune-preserves-strategy");

            RaceOpponent? companion = null;
            RaceOpponent? onlineOpponent = null;
            try
            {
                var profile = new AiCompanionProfile("AUDIT-AI", vehicle.Id, AiStrategies.Attack, 0, -2.8f);
                companion = new RaceOpponent(route, vehicle, Array.Empty<CheckpointGate>(),
                    Array.Empty<RouteObstacle>(), Array.Empty<RouteJumpRamp>(), straightS,
                    profile.DriverName, profile.LaneOffset, profile, Array.Empty<RouteSpeedPad>());
                onlineOpponent = new RaceOpponent(route, vehicle, Array.Empty<CheckpointGate>(),
                    Array.Empty<RouteObstacle>(), Array.Empty<RouteJumpRamp>(), straightS,
                    "PLAYER 2", -2.8f, null, Array.Empty<RouteSpeedPad>());
                Check(Mathf.Abs(companion.Physics.TopSpeedScale - configuredMultiplier) < 1e-5f, "companion-scale-configured");
                Check(companion.TrackTuning.TrackId == route.Def.Id
                      && companion.EffectiveStrategy != null
                      && companion.EffectiveStrategy.CornerAggression > attack.CornerAggression,
                    "companion-track-tuning-applied");
                Check(Mathf.Abs(onlineOpponent.Physics.TopSpeedScale - 1f) < 1e-5f, "online-opponent-scale-1.0");
                GD.Print($"[FeatureAudit] aiBoost=+{configuredBonus * 100f:0}% range=+0..+10% aiScale={companion.Physics.TopSpeedScale:0.000} onlineScale={onlineOpponent.Physics.TopSpeedScale:0.000} autopilotBase={baseSpeed * 3.6f:0.0}kph autopilotAI={aiSpeed * 3.6f:0.0}kph ratio={speedRatio:0.000}");
                GD.Print($"[FeatureAudit] aggression attack corner={attack.CornerAggression:0.00} nitro={attack.NitroAggression:0.00} pace={attack.SpeedScale:0.000} overtakeGap=12m laneStep={trafficProbe.LaneDelta:0.000}");
                GD.Print($"[FeatureAudit] aiTrackTuning official={tunedTrackIds.Count} workshop=dynamic apexCorner={adaptedAttack.CornerAggression:0.000} redwoodStraight={redwoodTune.StraightLimitScale:0.00} duneStraight={duneTune.StraightLimitScale:0.00} cityLaneRate={cityTune.LaneRateScale:0.00} endlessRubber={endlessTune.RubberBandScale:0.00}");
            }
            finally
            {
                companion?.Free();
                onlineOpponent?.Free();
            }
        }

        if (failures.Count == 0)
            return "[FeatureAudit] PASS jump=5s-nitro pad=6s-nitro no-stack itemPlan AI=+0..10% slider aggressive per-track adaptive tuning verified";
        return $"[FeatureAudit] FAIL {string.Join(",", failures)}";
    }

    private static float FindStraightS(TrackRoute route, float window, float minS, float maxS)
    {
        int n = route.Samples.Length;
        int steps = Mathf.Max(4, Mathf.RoundToInt(window / route.Ds));
        float bestS = minS;
        float bestCurvature = float.MaxValue;
        float stride = Mathf.Max(route.Ds * 2f, 8f);
        for (float s = minS; s <= maxS; s += stride)
        {
            int c = Mathf.Clamp(Mathf.RoundToInt(route.WrapS(s) / route.Ds), 0, n - 1);
            float worst = 0f;
            for (int k = 0; k < steps; k += 2)
            {
                int idx = route.Closed ? (c + k) % n : Mathf.Min(n - 1, c + k);
                worst = Mathf.Max(worst, Mathf.Abs(route.Samples[idx].Curvature));
            }
            if (worst < bestCurvature)
            {
                bestCurvature = worst;
                bestS = s;
            }
            if (bestCurvature < 0.0006f) break;
        }
        return bestS;
    }

    private static float AutoPilotTopSpeedProbe(TrackRoute route, VehicleDef def, float startS, float topSpeedScale)
    {
        var car = new VehiclePhysics(def, route) { TopSpeedScale = topSpeedScale };
        car.ResetAt(startS, true, VehiclePhysics.LaneOffset);
        Vector3 tangent = route.SampleTangent(startS);
        car.Velocity = tangent * (def.TopSpeed * 0.97f);
        for (int i = 0; i < 150; i++)
        {
            DriveInput input = car.AutoPilot(1f, 1f, VehiclePhysics.LaneOffset);
            car.Update(Dt, input);
        }
        return car.ForwardSpeed;
    }

    private static void SetPrivateFloat(object target, string fieldName, float value)
    {
        FieldInfo? field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        if (field == null) throw new InvalidOperationException($"missing field {fieldName}");
        field.SetValue(target, value);
    }

    private static void SetItemMode(bool enabled)
    {
        PropertyInfo? property = typeof(PlayerProfile).GetProperty(nameof(PlayerProfile.ItemModeEnabled),
            BindingFlags.Static | BindingFlags.Public);
        property?.SetValue(null, enabled);
    }
}
