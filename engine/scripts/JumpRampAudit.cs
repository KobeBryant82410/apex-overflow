using Godot;
using System;
using System.Collections.Generic;

namespace ApexOverflowNative;

/// <summary>
/// 飞坡专项无界面审计：规划约束、隧道剔除、几何构建与四车低/高速腾空落地回归。
/// 通过 APEX_JUMP_AUDIT=1 环境变量启用，不改变常规 --selftest 的测试范围。
/// </summary>
public static class JumpRampAudit
{
    private struct FlightResult
    {
        public bool Launched;
        public bool Landed;
        public bool Finite;
        public float Airtime;
        public float Peak;
        public float AirDistance;
        public float RawLandingLateral;
        public float GuardLimit;
        public float MaxAirCurvature;
        public float ApproachImpacts;
        public bool SawOnRamp;
        public float EndS;
        public float EndLateral;
        public float EndSpeed;
        public int Steps;
        public float LatAtRampStart;
        public float LatBandMin;
        public float LatBandMax;
        public bool CrossedRampBand;
    }

    public static int Run(Node host)
    {
        int failures = 0;
        GD.Print("[JumpAudit] ===== jump ramp placement / build / flight =====");
        foreach (TrackDef def in GameData.Tracks)
        {
            var route = new TrackRoute(def);
            List<RouteJumpRamp> planned = JumpRampKit.PlanAll(route, def);
            List<TunnelInfo> tunnels = TunnelKit.PlanAll(route, def);
            var playable = new List<RouteJumpRamp>(planned);
            playable.RemoveAll(r =>
            {
                float end = r.S + r.Length + 48f;
                for (int i = 0; i < tunnels.Count; i++)
                {
                    TunnelInfo t = tunnels[i];
                    if (r.S >= t.S0 - 45f && r.S <= t.S1 + 55f) return true;
                    if (end >= t.S0 - 25f && r.S <= t.S1 + 25f) return true;
                }
                return false;
            });

            int staticFails = 0;
            bool rampFree = JumpRampKit.IsRampFreeCity(def);
            if (rampFree)
            {
                if (planned.Count != 0 || playable.Count != 0) staticFails++;
            }
            else
            {
                if (planned.Count < JumpRampKit.MinRamps || planned.Count > JumpRampKit.MaxRamps) staticFails++;
                if (playable.Count < JumpRampKit.MinRamps && route.Length > 4000f) staticFails++;
            }

            float minGap = rampFree ? 0f : float.MaxValue;
            bool gatesOk = true, geometryFieldsOk = true, laneAlternates = true, tunnelClear = true;
            float worstCurv = 0f, worstSlope = 0f;
            List<float> gateS = BuildGateS(route, def);
            for (int i = 0; i < planned.Count; i++)
            {
                RouteJumpRamp r = planned[i];
                float end = r.S + r.Length;
                bool fieldsFinite = float.IsFinite(r.S) && float.IsFinite(r.Length) && float.IsFinite(r.Height)
                                    && float.IsFinite(r.Lateral) && float.IsFinite(r.HalfWidth);
                bool fieldRange = r.Length >= 10f && r.Length <= 18f
                                  && r.Height >= 1.2f && r.Height <= 2.4f
                                  && r.HalfWidth >= 1.8f && r.HalfWidth <= 2.8f
                                  && Mathf.Abs(r.Lateral) >= 1f
                                  && Mathf.Abs(r.Lateral) + r.HalfWidth <= route.HalfWidth - 0.25f;
                geometryFieldsOk &= fieldsFinite && fieldRange;
                if (i > 0)
                {
                    RouteJumpRamp prev = planned[i - 1];
                    minGap = Mathf.Min(minGap, r.S - (prev.S + prev.Length));
                    if ((r.Lateral > 0f) == (prev.Lateral > 0f)) laneAlternates = false;
                }
                for (int g = 0; g < gateS.Count; g++)
                {
                    float gs = gateS[g];
                    bool clear = gs <= r.S - 32f || gs >= end + 34f;
                    if (route.Closed && !clear) clear = gs + route.Length <= r.S - 32f || gs + route.Length >= end + 34f;
                    if (!clear) gatesOk = false;
                }
                for (int t = 0; t < tunnels.Count; t++)
                {
                    TunnelInfo tun = tunnels[t];
                    if (r.S >= tun.S0 - 45f && r.S <= tun.S1 + 55f) tunnelClear = false;
                    if (r.S + r.Length + 48f >= tun.S0 - 25f && r.S <= tun.S1 + 25f) tunnelClear = false;
                }
                int i0 = Mathf.Clamp(Mathf.FloorToInt((r.S - 14f) / route.Ds), 0, route.Samples.Length - 1);
                int i1 = Mathf.Clamp(Mathf.CeilToInt((end + 48f) / route.Ds), 0, route.Samples.Length - 1);
                for (int k = i0; k <= i1; k++) worstCurv = Mathf.Max(worstCurv, Mathf.Abs(route.Samples[k].Curvature));
                float grade = Mathf.Abs(route.SamplePosition(end).Y - route.SamplePosition(r.S).Y) / Mathf.Max(1f, r.Length);
                worstSlope = Mathf.Max(worstSlope, grade);
            }
            staticFails += (gatesOk ? 0 : 1) + (geometryFieldsOk ? 0 : 1) + (laneAlternates ? 0 : 1);
            staticFails += tunnelClear ? 0 : 1;

            ThemeStyle style = GameData.Style(def.IsEndless ? TrackTheme.Redwood : def.Theme);
            var holder = new Node3D { Name = "JumpAudit_" + def.Id };
            host.AddChild(holder);
            Node3D built = JumpRampKit.BuildAll(holder, route, def, style, playable);
            int countedTris = RuntimeAssets.CountTriangles(holder);
            bool buildOk = JumpRampKit.LastBuiltRamps == playable.Count
                           && countedTris == JumpRampKit.LastBuiltTriangles
                           && (countedTris > 0 || rampFree)
                           && built.GetChildCount() == playable.Count;
            if (!buildOk) staticFails++;

            int flights = 0, launches = 0, landings = 0, nonFinite = 0, outsideGuard = 0;
            float worstLandingLat = 0f, worstGuardExcess = 0f, worstAirtime = 0f, worstPeak = 0f;
            float worstAirDist = 0f, worstAirCurv = 0f, worstAirtimeLow = 0f, worstPeakLow = 99f;
            int flightFails = 0;
            int mediumFails = 0;
            int loggedFails = 0;
            foreach (VehicleDef vehicle in GameData.Vehicles)
            {
                float highSpeed = vehicle.TopSpeed * 0.82f;
                foreach (RouteJumpRamp ramp in playable)
                {
                    FlightResult f = SimulateJump(route, def, vehicle, playable, ramp, highSpeed);
                    flights++;
                    if (f.Launched) launches++;
                    if (f.Landed) landings++;
                    if (!f.Finite) nonFinite++;
                    float excess = f.RawLandingLateral - f.GuardLimit;
                    if (excess > 0.05f) outsideGuard++;
                    worstLandingLat = Mathf.Max(worstLandingLat, f.RawLandingLateral);
                    worstGuardExcess = Mathf.Max(worstGuardExcess, excess);
                    worstAirtime = Mathf.Max(worstAirtime, f.Airtime);
                    worstPeak = Mathf.Max(worstPeak, f.Peak);
                    worstAirDist = Mathf.Max(worstAirDist, f.AirDistance);
                    worstAirCurv = Mathf.Max(worstAirCurv, f.MaxAirCurvature);

                    bool ok = f.Launched && f.Landed && f.Finite && f.Airtime > 0.15f
                              && f.Peak > ramp.Height * 0.92f
                              && f.RawLandingLateral <= f.GuardLimit + 0.05f;
                    if (!ok)
                    {
                        flightFails++;
                        if (loggedFails++ < 10)
                        {
                            GD.PrintErr($"[JumpAudit] FLIGHT_FAIL {def.Id} {vehicle.Id} rampS={ramp.S:0.0} v={highSpeed:0.0} " +
                                        $"launch={f.Launched} land={f.Landed} finite={f.Finite} air={f.Airtime:0.00}s " +
                                        $"peak={f.Peak:0.00}m dist={f.AirDistance:0.0}m rawLat={f.RawLandingLateral:0.00}/{f.GuardLimit:0.00} " +
                                        $"curv={f.MaxAirCurvature:0.0000} endS={f.EndS:0.0} endLat={f.EndLateral:0.00} " +
                                        $"endV={f.EndSpeed:0.0} sawRamp={f.SawOnRamp} steps={f.Steps} crossBand={f.CrossedRampBand} " +
                                        $"latStart={f.LatAtRampStart:0.00} latBand=[{f.LatBandMin:0.00},{f.LatBandMax:0.00}] wantLat={ramp.Lateral:0.00}");
                        }
                    }

                    FlightResult medium = SimulateJump(route, def, vehicle, playable, ramp, vehicle.TopSpeed * 0.70f);
                    bool mediumOk = medium.Launched && medium.Landed && medium.Finite && medium.Airtime > 0.15f
                                    && medium.Peak > ramp.Height * 0.92f
                                    && medium.RawLandingLateral <= medium.GuardLimit + 0.05f;
                    if (!mediumOk) mediumFails++;
                }
            }

            VehicleDef lowVehicle = GameData.Vehicle("redwood-r5");
            foreach (RouteJumpRamp ramp in playable)
            {
                FlightResult f = SimulateJump(route, def, lowVehicle, playable, ramp, 18f);
                flights++;
                if (f.Launched) launches++;
                if (f.Landed) landings++;
                if (!f.Finite) nonFinite++;
                worstAirtimeLow = Mathf.Max(worstAirtimeLow, f.Airtime);
                worstPeakLow = Mathf.Min(worstPeakLow, f.Peak);
                bool ok = f.Launched && f.Landed && f.Finite && f.Airtime > 0.15f
                          && f.Peak > ramp.Height * 0.92f
                          && f.RawLandingLateral <= f.GuardLimit + 0.05f;
                if (!ok)
                {
                    flightFails++;
                    if (loggedFails++ < 10)
                    {
                        GD.PrintErr($"[JumpAudit] FLIGHT_FAIL_LOW {def.Id} {lowVehicle.Id} rampS={ramp.S:0.0} " +
                                    $"launch={f.Launched} land={f.Landed} air={f.Airtime:0.00}s peak={f.Peak:0.00}m " +
                                    $"rawLat={f.RawLandingLateral:0.00}/{f.GuardLimit:0.00}");
                    }
                }
            }

            bool flightOk = flightFails == 0;
            if (!flightOk) failures++;
            if (staticFails > 0) failures++;
            bool okAll = staticFails == 0 && flightOk;
            GD.Print($"[JumpAudit] TRACK {def.Id} planned={planned.Count} playable={playable.Count} tunnels={tunnels.Count} " +
                     $"tris={countedTris:N0} minTris={JumpRampKit.LastBuiltMinTriangles:N0} maxTris={JumpRampKit.LastBuiltMaxTriangles:N0} " +
                     $"rampFreeCity={rampFree} staticOk={staticFails == 0} gates={gatesOk} fields={geometryFieldsOk} alternate={laneAlternates} " +
                     $"tunnelClear={tunnelClear} build={buildOk} minGap={minGap:0}m curv={worstCurv:0.0000} slope={worstSlope:0.000} " +
                     $"flights={flights} launch={launches} land={landings} flightFails={flightFails} nonFinite={nonFinite} " +
                     $"burst(70%)Fails={mediumFails} " +
                     $"outsideGuard={outsideGuard} maxRawLat={worstLandingLat:0.0} guardExcess={worstGuardExcess:0.0} " +
                     $"airHigh=[{worstAirtime:0.00}s,{worstAirDist:0.0}m,peak={worstPeak:0.0}m,curv={worstAirCurv:0.0000}] " +
                     $"airLow=[{worstAirtimeLow:0.00}s,minPeak={worstPeakLow:0.00}m] {(okAll ? "PASS" : "FAIL")}");
            holder.Free();
        }
        GD.Print($"[JumpAudit] RESULT {(failures == 0 ? "PASS" : "FAIL")} failures={failures}");
        return failures;
    }

    private static List<float> BuildGateS(TrackRoute route, TrackDef def)
    {
        int gateCount = def.IsEndless ? route.ZoneThemes.Length : 8;
        var gateS = new List<float>(gateCount) { route.WrapS(46f) };
        for (int g = 1; g < gateCount; g++)
        {
            float gs = def.IsEndless ? route.Length * (g + 0.5f) / gateCount : route.Length * g / gateCount;
            if (!def.IsEndless && !route.Closed && g == gateCount - 1) gs = route.Length - 18f;
            gateS.Add(route.WrapS(gs));
        }
        return gateS;
    }

    private static FlightResult SimulateJump(
        TrackRoute route,
        TrackDef track,
        VehicleDef vehicle,
        IReadOnlyList<RouteJumpRamp> ramps,
        RouteJumpRamp ramp,
        float targetSpeed)
    {
        var result = new FlightResult { Finite = true, GuardLimit = 0f };
        var physics = new VehiclePhysics(vehicle, route);
        physics.SetJumpRamps(ramps);
        float approach = 70f;
        float startS = Mathf.Clamp(ramp.S - approach, 6f, route.Length - 10f);
        physics.ResetAt(startS, true);
        RouteSample startSample = route.Samples[Mathf.Clamp(Mathf.RoundToInt(startS / route.Ds), 0, route.Samples.Length - 1)];
        Vector3 lanePos = startSample.Pos + startSample.Right * ramp.Lateral;
        Vector3 flatTan = new(startSample.Tan.X, 0f, startSample.Tan.Z);
        flatTan = flatTan.LengthSquared() > 1e-8f ? flatTan.Normalized() : Vector3.Forward;
        physics.Position = lanePos;
        physics.Yaw = Mathf.Atan2(flatTan.X, flatTan.Z);
        physics.Velocity = flatTan * targetSpeed;
        physics.HintIndex = Mathf.Clamp(Mathf.RoundToInt(startS / route.Ds), 0, route.Samples.Length - 1);
        RouteProjection initialProj = route.Project(lanePos, physics.HintIndex);
        initialProj.Lateral = ramp.Lateral;
        physics.Proj = initialProj;

        const float dt = 1f / 120f;
        int launchFrame = -1;
        float launchS = -1f;
        float prevS = startS;
        int guardBefore = 0;
        int maxSteps = 2400;
        for (int step = 0; step < maxSteps; step++)
        {
            Vector3 prePos = physics.Position;
            float preS = physics.Proj.S;
            int preIdx = physics.HintIndex;
            float speed = Mathf.Max(0f, physics.ForwardSpeed);
            float look = Mathf.Clamp(10f + speed * 0.48f, 10f, 52f);
            float targetS = Mathf.Clamp(physics.Proj.S + look, 0f, route.Length - 0.5f);
            Vector3 targetPos = route.SamplePosition(targetS);
            int targetIdx = Mathf.Clamp(Mathf.RoundToInt(targetS / route.Ds), 0, route.Samples.Length - 1);
            targetPos += route.Samples[targetIdx].Right * ramp.Lateral;
            Vector3 toTarget = targetPos - physics.Position;
            toTarget.Y = 0f;
            float desiredYaw = Mathf.Atan2(toTarget.X, toTarget.Z);
            float angErr = Mathf.Wrap(desiredYaw - physics.Yaw, -MathF.PI, MathF.PI);
            float steerMax = vehicle.SteerMaxDeg * MathF.PI / 180f;
            float steer = Mathf.Clamp(angErr / Mathf.Max(0.05f, steerMax * 1.15f), -1f, 1f);
            float throttle = speed < targetSpeed - 0.6f ? Mathf.Clamp((targetSpeed - speed) / 3.5f + 0.35f, 0f, 1f) : 0.2f;
            float brake = speed > targetSpeed + 1.5f ? Mathf.Clamp((speed - targetSpeed) / 6f, 0f, 1f) : 0f;
            var input = new DriveInput { Throttle = throttle, Brake = brake, Steer = steer };
            int launchesBefore = physics.JumpLaunches;
            physics.Update(dt, input);
            result.Steps = step + 1;
            result.EndS = physics.Proj.S;
            result.EndLateral = physics.Proj.Lateral;
            result.EndSpeed = physics.ForwardSpeed;
            if (!result.CrossedRampBand && preS < ramp.S && physics.Proj.S >= ramp.S)
            {
                result.CrossedRampBand = true;
                result.LatAtRampStart = physics.Proj.Lateral;
                result.LatBandMin = physics.Proj.Lateral;
                result.LatBandMax = physics.Proj.Lateral;
            }
            if (result.CrossedRampBand && physics.Proj.S >= ramp.S && physics.Proj.S <= ramp.S + ramp.Length)
            {
                result.LatBandMin = Mathf.Min(result.LatBandMin, physics.Proj.Lateral);
                result.LatBandMax = Mathf.Max(result.LatBandMax, physics.Proj.Lateral);
            }
            if (physics.OnRamp) result.SawOnRamp = true;
            if (!float.IsFinite(physics.Position.X) || !float.IsFinite(physics.Position.Y) || !float.IsFinite(physics.Position.Z)
                || !float.IsFinite(physics.Velocity.X) || !float.IsFinite(physics.Velocity.Z)
                || !float.IsFinite(physics.Proj.S) || !float.IsFinite(physics.Proj.Lateral))
                result.Finite = false;

            if (physics.JumpLaunches > launchesBefore)
            {
                result.Launched = true;
                launchFrame = step;
                launchS = physics.Proj.S;
                result.Peak = physics.AirHeight;
                // 记录起跳瞬间的护栏限制，落地时用来判断是否被 UpdateAirborne 静默拉回。
                result.GuardLimit = GuardCenter(physics, physics.Proj);
                guardBefore = physics.GuardrailHits;
            }
            if (launchFrame >= 0 && physics.Airborne)
            {
                int a = Mathf.Clamp(Mathf.FloorToInt(preS / route.Ds), 0, route.Samples.Length - 1);
                int b = Mathf.Clamp(Mathf.CeilToInt(physics.Proj.S / route.Ds), 0, route.Samples.Length - 1);
                for (int k = Mathf.Min(a, b); k <= Mathf.Max(a, b); k++)
                    result.MaxAirCurvature = Mathf.Max(result.MaxAirCurvature, Mathf.Abs(route.Samples[k].Curvature));
                result.Peak = Mathf.Max(result.Peak, physics.AirHeight);
            }
            if (launchFrame >= 0 && physics.JumpLandings > 0)
            {
                result.Landed = true;
                result.Airtime = physics.LastJumpAirtime;
                result.Peak = Mathf.Max(result.Peak, physics.LastJumpPeakHeight);
                result.AirDistance = Mathf.Max(0f, physics.Proj.S - launchS);
                Vector3 rawLanding = prePos + physics.Velocity * dt;
                RouteProjection rawProj = route.Project(rawLanding, preIdx);
                result.RawLandingLateral = Mathf.Abs(rawProj.Lateral);
                result.ApproachImpacts = Mathf.Max(0f, guardBefore);
                break;
            }
            prevS = physics.Proj.S;
            if (!result.Launched && step > 900) break;
        }
        return result;
    }

    private static float GuardCenter(VehiclePhysics physics, RouteProjection q)
    {
        Vector3 fwd = new(Mathf.Sin(physics.Yaw), 0f, Mathf.Cos(physics.Yaw));
        Vector3 right = new(fwd.Z, 0f, -fwd.X);
        float halfW = physics.Def.CarWidth * 0.5f;
        float halfL = physics.Def.CarLength * 0.5f;
        float lateralExtent = halfW * Mathf.Abs(right.Dot(q.Right)) + halfL * Mathf.Abs(fwd.Dot(q.Right));
        return physics.Route.HalfWidth + physics.RailLateralOffset
               - VehiclePhysics.RailInnerFaceInset - VehiclePhysics.RailClearance - lateralExtent;
    }
}
