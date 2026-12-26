using Godot;
using System;
using System.Collections.Generic;
using System.Reflection;

namespace ApexOverflowNative;

/// <summary>
/// 纯逻辑功能验收：飞坡增益、道具模式加速路块、AI 陪跑极速与自动驾驶目标速度。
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

        // ── 1. 飞坡：落地后 5 秒 +15%，到期消失 ──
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
            Check(Mathf.Abs(jumper.ActiveBoostMultiplier - 1.15f) < 0.002f, "jump-multiplier-1.15");
            Check(jumper.JumpBoostRemaining > 4.94f && jumper.JumpBoostRemaining <= 5.001f, "jump-duration-5s");
            int boostSteps = 0;
            float peakMultiplier = jumper.ActiveBoostMultiplier;
            while (jumper.JumpBoostActive && boostSteps < 420)
            {
                jumper.Update(Dt, throttle);
                peakMultiplier = Mathf.Max(peakMultiplier, jumper.ActiveBoostMultiplier);
                boostSteps++;
            }
            Check(!jumper.JumpBoostActive, "jump-expired");
            Check(boostSteps >= 290 && boostSteps <= 306, "jump-expiry-steps");
            Check(peakMultiplier <= 1.151f, "jump-no-stack");
            Check(Mathf.Abs(jumper.ActiveBoostMultiplier - 1f) < 0.002f, "jump-multiplier-restored");
            GD.Print($"[FeatureAudit] jump landed={landed} steps={boostSteps} peakMul={peakMultiplier:0.000} activeAfter={jumper.JumpBoostActive}");
        }

        // ── 2. 加速路块：压过 6 秒 +10%，离开后到期 ──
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
                Multiplier = 1.10f,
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
            Check(Mathf.Abs(driver.ActiveBoostMultiplier - 1.10f) < 0.002f, "pad-multiplier-1.10");
            Check(driver.SpeedPadRemaining > 5.94f && driver.SpeedPadRemaining <= 6.001f, "pad-duration-6s");
            int padSteps = 0;
            float peakMultiplier = driver.ActiveBoostMultiplier;
            while (driver.SpeedPadActive && padSteps < 480)
            {
                driver.Update(Dt, throttle);
                peakMultiplier = Mathf.Max(peakMultiplier, driver.ActiveBoostMultiplier);
                padSteps++;
            }
            Check(!driver.SpeedPadActive, "pad-expired");
            Check(padSteps >= 350 && padSteps <= 366, "pad-expiry-steps");
            Check(peakMultiplier <= 1.101f, "pad-no-stack");
            Check(Mathf.Abs(driver.ActiveBoostMultiplier - 1f) < 0.002f, "pad-multiplier-restored");
            GD.Print($"[FeatureAudit] pad triggered={triggered} count={driver.SpeedPadTriggers} steps={padSteps} peakMul={peakMultiplier:0.000} activeAfter={driver.SpeedPadActive}");
        }

        // ── 3. 飞坡与路块同时生效：取最大倍率，不叠乘成 1.265 ──
        {
            var both = new VehiclePhysics(vehicle, route);
            SetPrivateFloat(both, "_jumpBoostRemaining", 4.5f);
            SetPrivateFloat(both, "_speedPadBoostRemaining", 3.5f);
            float multiplier = both.ActiveBoostMultiplier;
            Check(both.JumpBoostActive && both.SpeedPadActive, "both-active");
            Check(Mathf.Abs(multiplier - 1.15f) < 0.0005f && multiplier < 1.151f, "both-max-not-product");
            GD.Print($"[FeatureAudit] combined multiplier={multiplier:0.000} (expected 1.150, product would be 1.265)");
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
                    if (Mathf.Abs(pad.Duration - 6f) > 1e-4f || Mathf.Abs(pad.Multiplier - 1.10f) > 1e-4f)
                        timed = false;
                }
                Check(timed, "item-mode-pad-spec-6s-1.10");
                GD.Print($"[FeatureAudit] itemMode offPads={offPads.Count} onPads={onPads.Count} ramps={ramps.Count}");
            }
            finally
            {
                SetItemMode(previousItem);
                System.Environment.SetEnvironmentVariable("APEX_ITEM_MODE", previousEnv);
            }
        }

        // ── 5. AI 陪跑极速 +8%，联机玩家对手保持 1.0；AutoPilot 目标速度确实提升 ──
        {
            Check(Mathf.Abs(RaceOpponent.AiTopSpeedMultiplier - 1.08f) < 1e-5f, "ai-constant-1.08");
            float baseSpeed = AutoPilotTopSpeedProbe(route, vehicle, straightS, 1f);
            float aiSpeed = AutoPilotTopSpeedProbe(route, vehicle, straightS, RaceOpponent.AiTopSpeedMultiplier);
            float speedRatio = aiSpeed / Mathf.Max(1f, baseSpeed);
            Check(speedRatio > 1.025f && speedRatio < 1.14f, "ai-autopilot-top-speed-boost");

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
                Check(Mathf.Abs(companion.Physics.TopSpeedScale - 1.08f) < 1e-5f, "companion-scale-1.08");
                Check(Mathf.Abs(onlineOpponent.Physics.TopSpeedScale - 1f) < 1e-5f, "online-opponent-scale-1.0");
                GD.Print($"[FeatureAudit] aiScale={companion.Physics.TopSpeedScale:0.000} onlineScale={onlineOpponent.Physics.TopSpeedScale:0.000} autopilotBase={baseSpeed * 3.6f:0.0}kph autopilotAI={aiSpeed * 3.6f:0.0}kph ratio={speedRatio:0.000}");
            }
            finally
            {
                companion?.Free();
                onlineOpponent?.Free();
            }
        }

        if (failures.Count == 0)
            return "[FeatureAudit] PASS jump=5s/+15% pad=6s/+10% max-no-stack itemPlan AI=+8% autopilot boost verified";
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
