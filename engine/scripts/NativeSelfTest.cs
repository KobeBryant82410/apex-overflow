using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace ApexOverflowNative;

/// <summary>
/// 原生版无界面验收：路线闭合/自交、自动驾驶完赛、燃油时长、GLB 载入与面数。
/// 用法：Godot --headless --path engine -- --selftest
/// </summary>
public static class NativeSelfTest
{
    public static int Run(Node host)
    {
        if (OS.GetEnvironment("APEX_JUMP_AUDIT") == "1")
            return JumpRampAudit.Run(host);
        if (OS.GetEnvironment("APEX_SELFTEST_SCENE_ONLY") == "1")
            return RunSceneClosureOnly(host);
        int failures = 0;
        GD.Print("[ApexSelfTest] ===== profile persistence =====");
        {
            string profileProbe = PlayerProfile.RunSelfTestProbe();
            bool profileOk = profileProbe.Contains("PASS", StringComparison.Ordinal)
                             && !profileProbe.Contains("FAIL", StringComparison.Ordinal);
            if (!profileOk) failures++;
            GD.Print($"[ApexSelfTest] {profileProbe}");
        }
        GD.Print("[ApexSelfTest] ===== AI companion roster =====");
        {
            string aiProbe = AiCompanionRoster.RunSelfTestProbe();
            bool aiOk = aiProbe.Contains("PASS", StringComparison.Ordinal)
                        && !aiProbe.Contains("FAIL", StringComparison.Ordinal);
            if (!aiOk) failures++;
            GD.Print($"[ApexSelfTest] {aiProbe}");
        }
        GD.Print("[ApexSelfTest] ===== AI traffic decision layer =====");
        {
            string trafficProbe = AiTrafficAdvisor.RunSelfTestProbe();
            bool trafficOk = trafficProbe.Contains("PASS", StringComparison.Ordinal)
                             && !trafficProbe.Contains("FAIL", StringComparison.Ordinal);
            if (!trafficOk) failures++;
            GD.Print($"[ApexSelfTest] {trafficProbe}");
        }
        GD.Print("[ApexSelfTest] ===== RL overtake policy =====");
        {
            string rlProbe = AiOvertakeTrainer.RunPolicyAudit();
            if (!rlProbe.Contains("PASS", StringComparison.Ordinal)) failures++;
            GD.Print($"[ApexSelfTest] {rlProbe}");
        }
        GD.Print("[ApexSelfTest] ===== endless double fuel =====");
        {
            TrackDef endless = GameData.Track("endless-horizon");
            var probeRoute = new TrackRoute(endless);
            bool fuelOk = true;
            foreach (VehicleDef vehicle in GameData.AllVehicles)
            {
                var car = new VehiclePhysics(vehicle, probeRoute, RaceRules.FuelTankScale(endless));
                fuelOk &= Mathf.Abs(car.TankCapacity - vehicle.TankLiters * 2f) < 1e-4f
                          && Mathf.Abs(car.Fuel - car.TankCapacity) < 1e-4f
                          && Mathf.Abs(car.FuelRatio - 1f) < 1e-4f;
            }
            if (!fuelOk) failures++;
            GD.Print($"[ApexSelfTest] ENDLESS_FUEL multiplier={RaceRules.EndlessFuelMultiplier:0.00} cars={GameData.AllVehicles.Length} {(fuelOk ? "PASS" : "FAIL")}");
        }
        GD.Print("[ApexSelfTest] ===== feature audit: jump / speed pad / AI top speed =====");
        {
            string featureProbe = FeatureAudit.RunProbe();
            bool featureOk = featureProbe.Contains("PASS", StringComparison.Ordinal)
                             && !featureProbe.Contains("FAIL", StringComparison.Ordinal);
            if (!featureOk) failures++;
            GD.Print($"[ApexSelfTest] {featureProbe}");
        }
        GD.Print("[ApexSelfTest] ===== background music assets =====");
        {
            string musicProbe = GameMusic.RunProbe();
            bool musicOk = musicProbe.Contains("PASS", StringComparison.Ordinal)
                           && !musicProbe.Contains("FAIL", StringComparison.Ordinal);
            if (!musicOk) failures++;
            GD.Print($"[ApexSelfTest] {musicProbe}");
        }
        GD.Print("[ApexSelfTest] ===== workshop route stress =====");
        {
            string workshopProbe = WorkshopRoute.RunProbe(120);
            bool workshopOk = workshopProbe.Contains("PASS", StringComparison.Ordinal)
                              && !workshopProbe.Contains("FAIL", StringComparison.Ordinal);
            if (!workshopOk) failures++;
            GD.Print($"[ApexSelfTest] {workshopProbe}");
        }
        GD.Print("[ApexSelfTest] ===== routes =====");
        foreach (var def in GameData.Tracks)
        {
            var route = new TrackRoute(def);
            float lengthErr = route.Length - def.LengthMeters;
            float minSep = MinNonLocalSeparation(route);
            bool overlaps = minSep < def.HalfWidth * 2f + 0.8f;
            if (Mathf.Abs(lengthErr) > 1.5f) failures++;
            if (overlaps) failures++;
            float minY = float.MaxValue, maxY = float.MinValue;
            foreach (var smp in route.Samples) { if (smp.Pos.Y < minY) minY = smp.Pos.Y; if (smp.Pos.Y > maxY) maxY = smp.Pos.Y; }
            float maxCurv = 0f;
            int tightBends = 0, lastBend = -999;
            for (int bi = 0; bi < route.Samples.Length; bi++)
            {
                float ck = Mathf.Abs(route.Samples[bi].Curvature);
                if (ck > maxCurv) maxCurv = ck;
                if (ck > 0.004f && bi - lastBend > 40) { tightBends++; lastBend = bi; }
            }
            bool aboveGroundPlane = minY > -7.45f;
            if (def.Id == "hongkong")
            {
                aboveGroundPlane = true;
                for (int j = 0; j < route.Samples.Length; j++)
                    if (route.Samples[j].Pos.Y <= -7.45f && Mathf.Abs(route.Samples[j].Pos.Y - HongKongCircuit.DeckHeight(j * route.Ds)) > .15f)
                        aboveGroundPlane = false;
            }
            if (!aboveGroundPlane) failures++;
            float openGap = route.Samples[0].Pos.DistanceTo(route.Samples[^1].Pos);
            bool modeOk = def.Mode switch
            {
                "endless" => !route.Closed && def.IsEndless,
                "sprint" => !route.Closed && !def.IsEndless && openGap >= 2000f && def.ModeLabel == "点对点计时",
                _ => route.Closed && !def.IsEndless && def.ModeLabel == "计时环线",
            };
            if (!modeOk) failures++;
            var bounds = RouteBounds(route);
            GD.Print($"[ApexSelfTest] ROUTE {def.Id} length={route.Length:0.0}m target={def.LengthMeters:0}m " +
                     $"samples={route.Samples.Length} zones={route.ZoneCount} mode={def.Mode} closed={route.Closed} openGap={openGap:0.0}m modeOk={modeOk} " +
                     $"minSep={minSep:0.0}m elevation=[{minY:0.00},{maxY:0.00}]m maxCurv={maxCurv:0.0000} tightBends={tightBends} bounds=({bounds.Size.X:0.0},{bounds.Size.Z:0.0}) " +
                     $"{(Mathf.Abs(lengthErr) <= 1.5f && !overlaps && aboveGroundPlane && modeOk ? "PASS" : "FAIL")}");
            if (Mathf.Abs(lengthErr) > 1.5f) GD.PrintErr($"[ApexSelfTest] length mismatch {def.Id}: {lengthErr:0.00}m");
            if (overlaps) GD.PrintErr($"[ApexSelfTest] route self-overlap {def.Id}: minSep={minSep:0.0}m < {def.HalfWidth * 2f + 0.8f:0.0}m");
            if (!aboveGroundPlane) GD.PrintErr($"[ApexSelfTest] road below ground plane {def.Id}: minY={minY:0.00}m");
        }

        GD.Print("[ApexSelfTest] ===== scene closure / full-map render loop =====");
        string? sceneFilter = OS.GetEnvironment("APEX_SELFTEST_TRACK");
        foreach (var def in GameData.Tracks)
        {
            if (!string.IsNullOrEmpty(sceneFilter) && def.Id != sceneFilter) continue;
            var world = new RaceWorld(def);
            host.AddChild(world);
            SceneClosureReport report = world.LatestSceneClosure ?? world.RunSceneClosureAudit();
            bool closureOk = report.Closed
                             && report.Samples == 36
                             && report.GeometryNodes > 0
                             && report.UnmanagedRangeGeometry == 0
                             && report.StreamingWindowViolations == 0;
            if (!closureOk) failures++;
            GD.Print($"[ApexSelfTest] SCENE_CLOSURE track={def.Id} closed={report.Closed} {report.Summary} " +
                     $"{(closureOk ? "PASS" : "FAIL")}");
            world.Free();
        }

        GD.Print("[ApexSelfTest] ===== vehicles / GLB =====");
        var holder = new Node3D { Name = "SelfTestVehicles" };
        host.AddChild(holder);
        foreach (var def in GameData.AllVehicles)
        {
            var visual = new VehicleVisual();
            holder.AddChild(visual);
            visual.Build(def);
            string expected = string.IsNullOrEmpty(def.ModelPath) ? "procedural" : "glb";
            string actual = visual.UsingGlb ? "glb" : "procedural";
            bool ok = actual == expected;
            if (!ok) failures++;
            GD.Print($"[ApexSelfTest] VEHICLE {def.Id} mode={actual} tris={visual.RenderedTriangles} " +
                     $"info=\"{visual.LoadInfo}\" {(ok ? "PASS" : "FAIL")}");
            holder.RemoveChild(visual);
            visual.Free();
        }

        GD.Print("[ApexSelfTest] ===== checkpoint gates + gate crowds =====");
        RunCheckpointGateCrowdAudit(host, ref failures);

        GD.Print("[ApexSelfTest] ===== high-poly city towers =====");
        {
            string towerProbe = HighPolyCityTowerKit.RunProbe(true);
            bool towerOk = towerProbe.Contains("PASS", StringComparison.Ordinal)
                           && !towerProbe.Contains("FAIL", StringComparison.Ordinal);
            if (!towerOk) failures++;
            GD.Print($"[ApexSelfTest] {towerProbe}");
        }

        GD.Print("[ApexSelfTest] ===== full-scan city trees + high-poly geometric LODs =====");
        {
            string treeProbe = CityTreeKit.RunProbe();
            bool treeOk = treeProbe.Contains("PASS", StringComparison.Ordinal)
                          && !treeProbe.Contains("FAIL", StringComparison.Ordinal);
            if (!treeOk) failures++;
            GD.Print($"[ApexSelfTest] {treeProbe}");
        }

        GD.Print("[ApexSelfTest] ===== high-poly far shell =====");
        {
            string farProbe = FarShellKit.RunProbe();
            bool farOk = farProbe.Contains("PASS", StringComparison.Ordinal)
                         && !farProbe.Contains("FAIL", StringComparison.Ordinal);
            if (!farOk) failures++;
            GD.Print($"[ApexSelfTest] {farProbe}");
        }

        GD.Print("[ApexSelfTest] ===== solid rock mesh topology =====");
        {
            string rockProbe = RockMeshAudit.RunProbe();
            bool rockOk = rockProbe.Contains("PASS", StringComparison.Ordinal)
                          && !rockProbe.Contains("FAIL", StringComparison.Ordinal);
            if (!rockOk) failures++;
            GD.Print($"[ApexSelfTest] {rockProbe}");
        }

        GD.Print("[ApexSelfTest] ===== high-poly tunnels =====");
        foreach (var def in GameData.Tracks)
        {
            var route = new TrackRoute(def);
            ThemeStyle baseStyle = GameData.Style(def.IsEndless ? TrackTheme.Redwood : def.Theme);
            ThemeStyle TunnelStyleAt(float s) => def.IsEndless ? GameData.Style(route.ThemeAt(s)) : baseStyle;
            var tunnelHolder = new Node3D { Name = "SelfTestTunnels_" + def.Id };
            host.AddChild(tunnelHolder);
            List<TunnelInfo> tunnels = TunnelKit.BuildAll(tunnelHolder, route, def, baseStyle, TunnelStyleAt);
            int expected = def.IsEndless ? route.ZoneCount / 2 : def.Theme == TrackTheme.Alpine ? 2 : 1;
            int minTris = tunnels.Count > 0 ? tunnels.Min(t => t.Triangles) : 0;
            int totalTris = tunnels.Sum(t => t.Triangles);
            bool geometryOk = tunnels.Count == expected && tunnels.All(t =>
                t.S1 - t.S0 >= 100f
                && t.Clearance >= 8.5f
                && t.HalfWidth >= route.HalfWidth + 4.25f
                && t.Triangles >= 30_000);
            bool routeOk = tunnels.All(t => t.S0 >= 0f && t.S1 <= route.Length + 0.5f);
            bool themeOk = tunnels.All(t => t.Theme != TrackTheme.Endless);
            bool ok = geometryOk && routeOk && themeOk && tunnelHolder.GetChildCount() == tunnels.Count;
            if (!ok) failures++;
            GD.Print($"[ApexSelfTest] TUNNEL_AUDIT track={def.Id} count={tunnels.Count}/{expected} " +
                     $"minTris={minTris} totalTris={totalTris} clearanceMin={(tunnels.Count > 0 ? tunnels.Min(t => t.Clearance) : 0f):0.00}m " +
                     $"spanOk={routeOk} themeOk={themeOk} {(ok ? "PASS" : "FAIL")}");
            tunnelHolder.Free();
        }

        GD.Print("[ApexSelfTest] ===== steering mapping =====");
        {
            var probeRoute = new TrackRoute(GameData.Tracks[0]);
            bool steerOk = true;
            var steeringSummary = new List<string>();
            foreach (VehicleDef vehicleDef in GameData.AllVehicles)
            {
                float baseYaw = new VehiclePhysics(vehicleDef, probeRoute).Yaw;
                VehiclePhysics Probe(bool leftPressed, bool rightPressed)
                {
                    var probe = new VehiclePhysics(vehicleDef, probeRoute);
                    var input = new DriveInput { Throttle = 0.6f, Steer = GameRoot.KeyboardSteer(leftPressed, rightPressed) };
                    for (int i = 0; i < 36; i++) probe.Update(1f / 60f, input);
                    return probe;
                }
                float leftDelta = Mathf.Wrap(Probe(true, false).Yaw - baseYaw, -Mathf.Pi, Mathf.Pi);
                float rightDelta = Mathf.Wrap(Probe(false, true).Yaw - baseYaw, -Mathf.Pi, Mathf.Pi);
                bool vehicleOk = leftDelta > 0.01f && rightDelta < -0.01f;
                steerOk &= vehicleOk;
                steeringSummary.Add($"{vehicleDef.Id}={leftDelta:0.000}/{rightDelta:0.000}");
            }
            if (!steerOk) failures++;
            GD.Print($"[ApexSelfTest] STEER_MAP cars={steeringSummary.Count} left/right={string.Join(" ", steeringSummary)} {(steerOk ? "PASS" : "FAIL")}");
        }

        GD.Print("[ApexSelfTest] ===== gate post + guardrail collision =====");
        {
            var probeRoute = new TrackRoute(GameData.Tracks[0]);
            VehicleDef probeVehicle = GameData.Vehicles[0];
            const float dt = 1f / 60f;

            var hitCar = new VehiclePhysics(probeVehicle, probeRoute);
            float gateS = 3000f;
            int gateIdx = Mathf.Clamp(Mathf.RoundToInt(gateS / probeRoute.Ds), 0, probeRoute.Samples.Length - 1);
            RouteSample gateSample = probeRoute.Samples[gateIdx];
            Vector3 postPos = gateSample.Pos + gateSample.Right * VehiclePhysics.LaneOffset;
            hitCar.SetObstacles(new[]
            {
                new RouteObstacle
                {
                    BasePosition = postPos,
                    Radius = 0.5f,
                    Height = 10f,
                    S = gateSample.S,
                    Lateral = VehiclePhysics.LaneOffset,
                    Label = "probe-post",
                },
            });
            float startS = gateSample.S - 4.5f;
            int startIdx = Mathf.Clamp(Mathf.RoundToInt(startS / probeRoute.Ds), 0, probeRoute.Samples.Length - 1);
            RouteSample startSample = probeRoute.Samples[startIdx];
            hitCar.ResetAt(startS, true);
            hitCar.Position = startSample.Pos + startSample.Right * VehiclePhysics.LaneOffset;
            hitCar.Yaw = Mathf.Atan2(startSample.Tan.X, startSample.Tan.Z);
            hitCar.Velocity = startSample.Tan * 34f;
            hitCar.HintIndex = startIdx;
            float minClearance = float.MaxValue;
            bool postTouched = false;
            float carRadius = Mathf.Max(0.55f, probeVehicle.CarWidth * 0.5f);
            float endOffset = Mathf.Max(0f, probeVehicle.CarLength * 0.5f - carRadius);
            float[] circleOffsets = { -endOffset, 0f, endOffset };
            for (int frame = 0; frame < 42; frame++)
            {
                hitCar.Update(dt, new DriveInput { Throttle = 1f });
                postTouched |= hitCar.ObstacleContact;
                Vector3 fwd = new(Mathf.Sin(hitCar.Yaw), 0f, Mathf.Cos(hitCar.Yaw));
                for (int c = 0; c < circleOffsets.Length; c++)
                {
                    Vector3 center = hitCar.Position + fwd * circleOffsets[c];
                    float dx = center.X - postPos.X;
                    float dz = center.Z - postPos.Z;
                    float clearance = MathF.Sqrt(dx * dx + dz * dz) - (carRadius + 0.5f);
                    minClearance = MathF.Min(minClearance, clearance);
                }
            }
            bool postOk = postTouched && hitCar.ObstacleHits > 0 && minClearance > -0.08f
                          && hitCar.Proj.S < gateSample.S + 2.5f && hitCar.SpeedKph < 65f;
            if (!postOk) failures++;
            GD.Print($"[ApexSelfTest] COLLISION_POST touched={postTouched} hits={hitCar.ObstacleHits} " +
                     $"minClearance={minClearance:0.000}m endS={hitCar.Proj.S - gateSample.S:+0.00;-0.00}m " +
                     $"speed={hitCar.SpeedKph:0.0}kph {(postOk ? "PASS" : "FAIL")}");

            var railCar = new VehiclePhysics(probeVehicle, probeRoute);
            float railS = 3200f;
            int railIdx = Mathf.Clamp(Mathf.RoundToInt(railS / probeRoute.Ds), 0, probeRoute.Samples.Length - 1);
            RouteSample railSample = probeRoute.Samples[railIdx];
            railCar.ResetAt(railS - 4f, true);
            railCar.Position = railSample.Pos + railSample.Right * (probeRoute.HalfWidth - 1.5f);
            railCar.Yaw = Mathf.Atan2(railSample.Tan.X, railSample.Tan.Z) + 0.24f;
            Vector3 railHeading = new(Mathf.Sin(railCar.Yaw), 0f, Mathf.Cos(railCar.Yaw));
            railCar.Velocity = railHeading * 38f;
            railCar.HintIndex = railIdx;
            float maxLateral = 0f;
            bool railTouched = false;
            for (int frame = 0; frame < 45; frame++)
            {
                railCar.Update(dt, new DriveInput { Throttle = 0.65f });
                railTouched |= railCar.GuardrailContact;
                maxLateral = Mathf.Max(maxLateral, Mathf.Abs(railCar.Proj.Lateral));
            }
            float guardSpan = railCar.GuardCenterLimit + 0.12f;
            bool railOk = railTouched && railCar.GuardrailHits > 0 && maxLateral <= guardSpan;
            if (!railOk) failures++;
            GD.Print($"[ApexSelfTest] COLLISION_RAIL touched={railTouched} hits={railCar.GuardrailHits} " +
                     $"maxLateral={maxLateral:0.000}m limit={railCar.GuardCenterLimit:0.000}m {(railOk ? "PASS" : "FAIL")}");
        }

        GD.Print("[ApexSelfTest] ===== procedural audio =====");
        {
            string audioProbe = GameAudio.RunOfflineProbe();
            bool audioOk = !audioProbe.Contains("FAIL", StringComparison.Ordinal);
            if (!audioOk) failures++;
            GD.Print($"[ApexSelfTest] {audioProbe}");
        }

        GD.Print("[ApexSelfTest] ===== chase camera =====");
        {
            var gt = GameData.Vehicles[0];
            var largeCar = GameData.Vehicles.OrderByDescending(vehicle => vehicle.CarLength).First();
            var globalPose = GameRoot.ComputeChaseCameraPose(false, gt.CarLength, gt.CarHeight, 0.62f);
            var neonPose = GameRoot.ComputeChaseCameraPose(true, gt.CarLength, gt.CarHeight, 0.62f);
            var largeNeon = GameRoot.ComputeChaseCameraPose(true, largeCar.CarLength, largeCar.CarHeight, 0.62f);
            var globalSlow = GameRoot.ComputeChaseCameraPose(false, gt.CarLength, gt.CarHeight, 0f);
            var globalFast = GameRoot.ComputeChaseCameraPose(false, gt.CarLength, gt.CarHeight, 1f);
            var neonSlow = GameRoot.ComputeChaseCameraPose(true, gt.CarLength, gt.CarHeight, 0f);
            var neonFast = GameRoot.ComputeChaseCameraPose(true, gt.CarLength, gt.CarHeight, 1f);
            static float ProjectedCarScale(GameRoot.ChaseCameraPose slow, GameRoot.ChaseCameraPose fast)
                => (slow.Dist / fast.Dist) * (Mathf.Tan(slow.Fov * Mathf.Pi / 360f) / Mathf.Tan(fast.Fov * Mathf.Pi / 360f));
            float globalSize = ProjectedCarScale(globalSlow, globalFast);
            float neonSize = ProjectedCarScale(neonSlow, neonFast);
            // 保持中高速电影感拉远，同时让车影占屏略收一档；霓虹仍比常规赛道更贴近，
            // 车长/车高更大的车型自动后退避让，避免近景穿模。
            bool camOk = neonPose.Dist < globalPose.Dist && globalPose.Dist < 7.05f
                         && neonPose.Fov < globalPose.Fov && globalPose.Fov < 60.1f
                         && neonPose.Height < globalPose.Height && globalPose.Height < 2.67f
                         && largeNeon.Dist > neonPose.Dist && largeNeon.Dist < 7.0f
                         && largeNeon.Height > neonPose.Height
                         // 高速只做小幅电影感拉远，且位置平滑已补偿车速：满速车距增量 ≤0.9m，屏幕车影保持低速的 2/3~3/4。
                         && (globalFast.Dist - globalSlow.Dist) <= 0.95f && (neonFast.Dist - neonSlow.Dist) <= 0.75f
                         && (globalFast.Fov - globalSlow.Fov) <= 6.2f && (neonFast.Fov - neonSlow.Fov) <= 5.7f
                         && globalSize >= 0.70f && globalSize <= 0.80f && neonSize >= 0.70f && neonSize <= 0.80f;
            if (!camOk) failures++;
            GD.Print($"[ApexSelfTest] CHASE_CAM global dist={globalPose.Dist:0.00} h={globalPose.Height:0.00} fov={globalPose.Fov:0.0} " +
                     $"neon dist={neonPose.Dist:0.00} h={neonPose.Height:0.00} fov={neonPose.Fov:0.0} " +
                     $"largeNeon dist={largeNeon.Dist:0.00} h={largeNeon.Height:0.00} " +
                     $"speedDelta global={globalFast.Dist - globalSlow.Dist:0.00}m neon={neonFast.Dist - neonSlow.Dist:0.00}m " +
                     $"fovDelta global={globalFast.Fov - globalSlow.Fov:0.0} neon={neonFast.Fov - neonSlow.Fov:0.0} " +
                     $"topScreenSize global={globalSize:0.000} neon={neonSize:0.000} {(camOk ? "PASS" : "FAIL")}");
        }

        GD.Print("[ApexSelfTest] ===== nitro surge =====");
        {
            var probeRoute = new TrackRoute(GameData.Tracks[0]);
            var boostCar = new VehiclePhysics(GameData.Vehicles[0], probeRoute);
            var plainCar = new VehiclePhysics(GameData.Vehicles[0], probeRoute);
            const float dt = 1f / 60f;
            float t = 0f;
            bool ready = false;
            while (t < 40f)
            {
                var ib = boostCar.AutoPilot(0.92f, 1.05f);
                var ip = plainCar.AutoPilot(0.92f, 1.05f);
                ib.Boost = false;
                ip.Boost = false;
                boostCar.Update(dt, ib);
                plainCar.Update(dt, ip);
                t += dt;
                if (boostCar.NitroReady && plainCar.NitroReady) { ready = true; break; }
            }
            bool stateOk = ready && boostCar.NitroTriggers == 0 && !boostCar.NitroActive && boostCar.NitroCharge >= 0.999f;
            float readyTime = t;

            for (int i = 0; i < 60; i++)
            {
                var ib = boostCar.AutoPilot(0.92f, 1.05f);
                var ip = plainCar.AutoPilot(0.92f, 1.05f);
                ib.Boost = true;
                ip.Boost = false;
                boostCar.Update(dt, ib);
                plainCar.Update(dt, ip);
                t += dt;
            }
            bool activeOk = boostCar.NitroActive && boostCar.NitroTriggers == 1
                            && boostCar.NitroBoostedTime > 0.9f && boostCar.NitroEnvelope > 0.85f;
            float speedGain = boostCar.ForwardSpeed - plainCar.ForwardSpeed;
            bool gainOk = speedGain > 0.6f;

            for (int i = 0; i < 126; i++)
            {
                var ib = boostCar.AutoPilot(0.92f, 1.05f);
                var ip = plainCar.AutoPilot(0.92f, 1.05f);
                ib.Boost = false;
                ip.Boost = false;
                boostCar.Update(dt, ib);
                plainCar.Update(dt, ip);
                t += dt;
            }
            bool endedOk = !boostCar.NitroActive && boostCar.NitroCooldownRemaining > 15.5f
                           && boostCar.NitroCooldownRemaining <= 16.0f && Mathf.Abs(boostCar.NitroBoostedTime - 3.0f) < 0.06f;

            float cooldownBefore = boostCar.NitroCooldownRemaining;
            for (int i = 0; i < 60; i++)
            {
                var ib = boostCar.AutoPilot(0.92f, 1.05f);
                var ip = plainCar.AutoPilot(0.92f, 1.05f);
                ib.Boost = true;
                ip.Boost = false;
                boostCar.Update(dt, ib);
                plainCar.Update(dt, ip);
                t += dt;
            }
            bool cooldownOk = !boostCar.NitroActive && boostCar.NitroTriggers == 1
                              && boostCar.NitroCooldownRemaining < cooldownBefore - 0.9f;

            float holdTime = 0f;
            while (holdTime < 16.5f && boostCar.NitroTriggers < 2)
            {
                var ib = boostCar.AutoPilot(0.92f, 1.05f);
                var ip = plainCar.AutoPilot(0.92f, 1.05f);
                ib.Boost = true;
                ip.Boost = false;
                boostCar.Update(dt, ib);
                plainCar.Update(dt, ip);
                holdTime += dt;
                t += dt;
            }
            bool retriggerOk = boostCar.NitroTriggers == 2 && boostCar.NitroActive && boostCar.NitroCharge < 0.1f;

            int plainTriggers = plainCar.NitroTriggers;
            plainCar.Fuel = 0f;
            for (int i = 0; i < 12; i++)
            {
                var emptyInput = plainCar.AutoPilot(0.92f, 1.05f);
                emptyInput.Boost = true;
                plainCar.Update(dt, emptyInput);
            }
            bool fuelGuardOk = !plainCar.NitroActive && plainCar.NitroTriggers == plainTriggers;
            bool ok = stateOk && activeOk && gainOk && endedOk && cooldownOk && retriggerOk && fuelGuardOk;
            if (!ok) failures++;
            GD.Print($"[ApexSelfTest] NITRO readyAt={readyTime:0.00}s charge={boostCar.NitroCharge:0.00} boostAccel={boostCar.NitroBoostAccel:0.00}m/s2 " +
                     $"gain={speedGain:0.00}m/s boosted={boostCar.NitroBoostedTime:0.00}s cooldown={boostCar.NitroCooldownRemaining:0.00}s " +
                     $"triggers={boostCar.NitroTriggers} plainTriggers={plainCar.NitroTriggers} " +
                     $"checks state={stateOk} active={activeOk} gain={gainOk} end={endedOk} cooldown={cooldownOk} retrigger={retriggerOk} fuelGuard={fuelGuardOk} " +
                     $"{(ok ? "PASS" : "FAIL")}");
        }

        GD.Print("[ApexSelfTest] ===== autopilot + fuel =====");
        GD.Print("[ApexSelfTest] ===== DEM high-poly mountains =====");
        DemMountainKit.Preload();
        foreach (var id in DemMountainKit.VariantIds)
        {
            var asset = DemMountainKit.Load(id);
            bool ok = asset != null
                      && asset.Triangles == DemMountainKit.TrianglesPerVariant
                      && asset.Vertices == (DemMountainKit.GridX + 1) * (DemMountainKit.GridZ + 1)
                      && asset.PeakY > 0.9f;
            string detail = "missing";
            if (asset != null)
            {
                var arrays = asset.Mesh.SurfaceGetArrays(0);
                var verts = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                var idx = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
                int nonFinite = 0;
                float maxY = 0f;
                foreach (var v in verts)
                {
                    if (!float.IsFinite(v.X) || !float.IsFinite(v.Y) || !float.IsFinite(v.Z)) nonFinite++;
                    if (v.Y > maxY) maxY = v.Y;
                }
                ok = ok && verts.Length == asset.Vertices && idx.Length / 3 == DemMountainKit.TrianglesPerVariant
                     && nonFinite == 0 && maxY > 0.9f;
                detail = $"verts={verts.Length} tris={idx.Length / 3} peakY={maxY:0.000} nonFinite={nonFinite}";
            }
            if (!ok) failures++;
            GD.Print($"[ApexSelfTest] DEM_MOUNTAIN {id} {detail} {(ok ? "PASS" : "FAIL")}");
        }

        GD.Print("[ApexSelfTest] ===== autopilot + fuel =====");
        foreach (var track in GameData.Tracks)
        {
            var route = new TrackRoute(track);
            foreach (var vehicle in new[] { GameData.Vehicles[0], GameData.Vehicles[2], GameData.Vehicles[3], GameData.Vehicles[4], GameData.HiddenVehicle })
            {
                if (track.IsEndless && vehicle.Id != "camaro-ls") continue;
                if (!track.IsEndless && vehicle.Id != "apex-gt" && track.Theme != TrackTheme.Dune) continue;
                var sim = Simulate(route, vehicle, track);
                // Lower bound from track distance and vehicle top speed, allowing 25% nitro headroom.
                float minSimSeconds = route.Length / (vehicle.TopSpeed * 1.25f);
                float maxSimSeconds = track.IsEndless ? 2400f : 1200f;
                bool ok = sim.Finished
                          && sim.SimSeconds >= minSimSeconds && sim.SimSeconds <= maxSimSeconds
                          && sim.Impacts == 0 && sim.OffroadPct < 1f
                          && (!track.IsEndless || sim.FuelLeft > 0.5f);
                if (!ok) failures++;
                GD.Print($"[ApexSelfTest] DRIVE track={track.Id} vehicle={vehicle.Id} " +
                         $"finished={sim.Finished} sim={sim.SimSeconds:0.0}s fuelLeft={sim.FuelLeft:0.00}L " +
                         $"km={sim.Distance / 1000f:0.00} offroad={sim.OffroadPct:0.0}% impacts={sim.Impacts} " +
                         $"avgKph={sim.AvgKph:0.0} {(ok ? "PASS" : "FAIL")}");
            }
        }

        GD.Print("[ApexSelfTest] ===== AI opponent race =====");
        {
            TrackDef aiTrack = GameData.Tracks[0];
            var aiRoute = new TrackRoute(aiTrack);
            var aiGates = new List<CheckpointGate>();
            for (int i = 0; i < 8; i++)
            {
                aiGates.Add(new CheckpointGate
                {
                    Info = new CheckpointGateInfo { S = CheckpointGateKit.Station(aiRoute, i, 8) },
                });
            }
            var aiOpponent = new RaceOpponent(aiRoute, GameData.Vehicles[1], aiGates,
                Array.Empty<RouteObstacle>(), Array.Empty<RouteJumpRamp>(), 8f);
            host.AddChild(aiOpponent);
            const float aiDt = 1f / 30f;
            float aiElapsed = 0f;
            float aiOffroad = 0f;
            int aiImpacts = 0;
            bool aiFinishedEvent = false;
            while (aiElapsed < 1200f && !aiOpponent.Finished)
            {
                aiFinishedEvent |= aiOpponent.Advance(aiDt, aiElapsed + aiDt);
                aiElapsed += aiDt;
                if (aiOpponent.Physics.Offroad) aiOffroad += aiDt;
                if (aiOpponent.Physics.ImpactThisFrame) aiImpacts++;
            }
            bool gatesIndependent = aiGates.All(g => !g.Passed);
            float aiOffroadPct = aiOffroad / MathF.Max(aiDt, aiElapsed) * 100f;
            bool aiOk = aiOpponent.Finished && aiFinishedEvent
                        && aiOpponent.FinishTime > 0f && aiOpponent.FinishTime < 720f
                        && aiOpponent.RaceS >= (aiRoute.Closed ? aiRoute.Length : aiGates[^1].Info.S - .05f) && gatesIndependent
                        && aiImpacts == 0 && aiOffroadPct < 1f;
            if (!aiOk) failures++;
            GD.Print($"[ApexSelfTest] AI_OPPONENT driver={RaceOpponent.DriverName} track={aiTrack.Id} " +
                     $"finished={aiOpponent.Finished} event={aiFinishedEvent} time={aiOpponent.FinishTime:0.0}s " +
                     $"raceS={aiOpponent.RaceS:0.0}/{aiRoute.Length:0.0}m gatesIndependent={gatesIndependent} " +
                     $"offroad={aiOffroadPct:0.0}% impacts={aiImpacts} {(aiOk ? "PASS" : "FAIL")}");
            aiOpponent.Free();
            foreach (CheckpointGate gate in aiGates) gate.Free();
        }

        GD.Print("[ApexSelfTest] ===== vehicle collision + AI recovery =====");
        {
            var colRoute = new TrackRoute(GameData.Tracks[0]);
            var colGates = new List<CheckpointGate>();
            for (int i = 0; i < 8; i++)
            {
                colGates.Add(new CheckpointGate
                {
                    Info = new CheckpointGateInfo { S = CheckpointGateKit.Station(colRoute, i, 8) },
                });
            }
            var colOpponent = new RaceOpponent(colRoute, GameData.Vehicles[1], colGates,
                Array.Empty<RouteObstacle>(), Array.Empty<RouteJumpRamp>(), 8f);
            host.AddChild(colOpponent);
            var playerCar = new VehiclePhysics(GameData.Vehicles[0], colRoute);
            playerCar.ResetAt(8f, refuel: true, lateral: -1.15f);
            Vector3 tangent = colOpponent.Physics.Proj.Tangent;
            tangent.Y = 0f;
            tangent = tangent.Normalized();
            Vector3 side = new(tangent.Z, 0f, -tangent.X);
            playerCar.Velocity = tangent * 22f - side * 12f;
            colOpponent.Physics.Velocity = tangent * 20f;
            Vector3 posA = playerCar.Position;
            Vector3 posB = colOpponent.Physics.Position;
            Vector3 velA = playerCar.Velocity;
            Vector3 velB = colOpponent.Physics.Velocity;
            bool contact = VehiclePhysics.ResolveVehicleCollision(playerCar, colOpponent.Physics);
            bool separated = !VehiclePhysics.ResolveVehicleCollision(playerCar, colOpponent.Physics);
            bool mutual = (playerCar.Position - posA).Length() > 0.001f
                          && (colOpponent.Physics.Position - posB).Length() > 0.001f
                          && (playerCar.Velocity - velA).Length() > 0.1f
                          && (colOpponent.Physics.Velocity - velB).Length() > 0.1f;
            bool hitsOk = playerCar.VehicleHits > 0 && colOpponent.Physics.VehicleHits > 0
                          && playerCar.LastImpactLabel == "vehicle"
                          && colOpponent.Physics.LastImpactLabel == "vehicle";
            const float colDt = 1f / 30f;
            float colElapsed = 0f;
            float colOffroad = 0f;
            float recoveredAt = 0f;
            bool colFinishedEvent = colOpponent.Advance(colDt, colDt);
            colElapsed += colDt;
            bool recoveryStarted = colOpponent.IsRecovering && colOpponent.RecoveryCount > 0;
            while (colElapsed < 1200f && !colOpponent.Finished)
            {
                colFinishedEvent |= colOpponent.Advance(colDt, colElapsed + colDt);
                colElapsed += colDt;
                if (colOpponent.Physics.Offroad) colOffroad += colDt;
                if (recoveryStarted && recoveredAt <= 0f && !colOpponent.IsRecovering)
                {
                    Vector3 colTan = colOpponent.Physics.Proj.Tangent;
                    float headingErr = Mathf.Abs(Mathf.Wrap(
                        Mathf.Atan2(colTan.X, colTan.Z) - colOpponent.Physics.Yaw, -Mathf.Pi, Mathf.Pi));
                    if (headingErr < 0.25f && Mathf.Abs(colOpponent.Physics.Proj.Lateral + 2.8f) < 1.8f)
                        recoveredAt = colElapsed;
                }
            }
            float colOffroadPct = colOffroad / MathF.Max(colDt, colElapsed) * 100f;
            bool colOk = contact && separated && mutual && hitsOk && recoveryStarted
                         && recoveredAt > 0f && recoveredAt <= 12f && colOpponent.Finished
                         && colFinishedEvent && colOpponent.RaceS >= (colRoute.Closed ? colRoute.Length : colGates[^1].Info.S - .05f) && colOffroadPct < 3f;
            if (!colOk) failures++;
            GD.Print($"[ApexSelfTest] AI_COLLISION contact={contact} separated={separated} mutual={mutual} " +
                     $"impacts={playerCar.VehicleHits}/{colOpponent.Physics.VehicleHits} recoveryStarted={recoveryStarted} " +
                     $"recoveredIn={recoveredAt:0.0}s finished={colOpponent.Finished} time={colOpponent.FinishTime:0.0}s " +
                     $"offroad={colOffroadPct:0.0}% {(colOk ? "PASS" : "FAIL")}");
            colOpponent.Free();
            foreach (CheckpointGate gate in colGates) gate.Free();
        }

        GD.Print($"[ApexSelfTest] RESULT {(failures == 0 ? "PASS" : "FAIL")} failures={failures}");
        holder.Free();
        VehicleVisual.ClearGlbCache();
        return failures;
    }

    /// <summary>只跑场景闭环审计（配合 APEX_SELFTEST_TRACK 做单图快速回归）。</summary>
    private static int RunSceneClosureOnly(Node host)
    {
        int failures = 0;
        GD.Print("[ApexSelfTest] ===== scene closure / full-map render loop (only) =====");
        string? sceneFilter = OS.GetEnvironment("APEX_SELFTEST_TRACK");
        foreach (var def in GameData.Tracks)
        {
            if (!string.IsNullOrEmpty(sceneFilter) && def.Id != sceneFilter) continue;
            var world = new RaceWorld(def);
            host.AddChild(world);
            SceneClosureReport report = world.LatestSceneClosure ?? world.RunSceneClosureAudit();
            bool closureOk = report.Closed
                             && report.Samples == 36
                             && report.GeometryNodes > 0
                             && report.UnmanagedRangeGeometry == 0
                             && report.StreamingWindowViolations == 0;
            if (!closureOk) failures++;
            GD.Print($"[ApexSelfTest] SCENE_CLOSURE track={def.Id} closed={report.Closed} {report.Summary} " +
                     $"{(closureOk ? "PASS" : "FAIL")}");
            world.Free();
        }
        GD.Print($"[ApexSelfTest] RESULT {(failures == 0 ? "PASS" : "FAIL")} failures={failures}");
        return failures;
    }

    /// <summary>只验收无尽地平线：54km 路线、切片对齐、双倍油箱自动驾驶与可选场景闭环。</summary>
    public static int RunEndlessAudit(Node host)
    {
        int failures = 0;
        TrackDef def = GameData.Track("endless-horizon");
        var route = new TrackRoute(def);
        float lengthErr = route.Length - def.LengthMeters;
        float minSep = MinNonLocalSeparation(route);
        float minY = float.MaxValue, maxY = float.MinValue, maxCurv = 0f;
        foreach (var smp in route.Samples)
        {
            minY = Mathf.Min(minY, smp.Pos.Y);
            maxY = Mathf.Max(maxY, smp.Pos.Y);
            maxCurv = Mathf.Max(maxCurv, Mathf.Abs(smp.Curvature));
        }
        GD.Print($"[EndlessAudit] ROUTE length={route.Length:0.0} target={def.LengthMeters:0} err={lengthErr:0.00} " +
                 $"minSep={minSep:0.0} minY={minY:0.00} maxY={maxY:0.00} maxCurv={maxCurv:0.0000} scale={route.ControlScale:0.000000} " +
                 $"worldHalf={def.WorldHalf:0} slices={route.EndlessCitySlices.Count} zones={route.ZoneCount}");
        if (Mathf.Abs(lengthErr) > 1.5f || minSep < def.HalfWidth * 2f + 0.8f || minY <= -7.45f || route.Closed)
        {
            failures++;
            GD.PrintErr($"[EndlessAudit] ROUTE FAIL thresholdMinSep={def.HalfWidth * 2f + 0.8f:0.0}");
        }

        foreach (var slice in route.EndlessCitySlices)
        {
            float maxYDev = 0f;
            for (float s = slice.StartStation + 2f; s <= slice.EndStation - 2f; s += 4f)
            {
                var pos = route.SamplePosition(s);
                maxYDev = Mathf.Max(maxYDev, Mathf.Abs(pos.Y - slice.RoadY));
            }
            Vector3 p0 = route.SamplePosition(slice.StartStation);
            Vector3 mapped0 = slice.MapSource(new Vector3(slice.SourcePoints[0].X, slice.SourceGroundY, slice.SourcePoints[0].Y));
            float xzErr = new Vector2(p0.X - mapped0.X, p0.Z - mapped0.Z).Length();
            Vector3 midRoute = route.SamplePosition(0.5f * (slice.StartStation + slice.EndStation));
            int midIdx = Mathf.RoundToInt(0.5f * (slice.SourcePoints.Length - 1));
            Vector2 mp = slice.SourcePoints[midIdx];
            Vector3 midMapped = slice.MapSource(new Vector3(mp.X, slice.SourceGroundY, mp.Y));
            float midErr = new Vector2(midRoute.X - midMapped.X, midRoute.Z - midMapped.Z).Length();
            bool ok = maxYDev < 0.03f && xzErr < 3f && midErr < 3f;
            if (!ok) failures++;
            GD.Print($"[EndlessAudit] SLICE {slice.CityId} zone={slice.ZoneIndex} s=[{slice.StartStation:0.0},{slice.EndStation:0.0}] " +
                     $"flatMaxDev={maxYDev:0.0000}m startXZErr={xzErr:0.00}m midXZErr={midErr:0.00}m roadY={slice.RoadY:0.0} {(ok ? "PASS" : "FAIL")}");
        }

        var vehicle = GameData.AllVehicles.First(v => v.Id == "camaro-ls");
        var sim = Simulate(route, vehicle, def);
        bool driveOk = sim.Finished && sim.SimSeconds <= 2400f && sim.Impacts == 0 && sim.OffroadPct < 1f && sim.FuelLeft > 0.5f;
        if (!driveOk) failures++;
        GD.Print($"[EndlessAudit] DRIVE finished={sim.Finished} sim={sim.SimSeconds:0.0}s fuelLeft={sim.FuelLeft:0.00}L " +
                 $"km={sim.Distance / 1000f:0.00} offroad={sim.OffroadPct:0.00}% impacts={sim.Impacts} avgKph={sim.AvgKph:0.0} {(driveOk ? "PASS" : "FAIL")}");

        if (OS.GetEnvironment("ENDLESS_AUDIT_SCENE") != "0")
        {
            var world = new RaceWorld(def);
            host.AddChild(world);
            SceneClosureReport report = world.LatestSceneClosure ?? world.RunSceneClosureAudit();
            bool closureOk = report.Closed && report.UnmanagedRangeGeometry == 0 && report.StreamingWindowViolations == 0;
            if (!closureOk) failures++;
            GD.Print($"[EndlessAudit] SCENE closed={report.Closed} {report.Summary} streaming={world.StreamingSummary} {(closureOk ? "PASS" : "FAIL")}");
            world.Free();
        }
        GD.Print($"[EndlessAudit] RESULT {(failures == 0 ? "PASS" : "FAIL")} failures={failures}");
        return failures;
    }

    private struct DriveResult
    {
        public bool Finished;
        public float SimSeconds;
        public float FuelLeft;
        public float Distance;
        public float OffroadPct;
        public int Impacts;
        public float AvgKph;
    }

    private static DriveResult Simulate(TrackRoute route, VehicleDef vehicle, TrackDef track)
    {
        var physics = new VehiclePhysics(vehicle, route, RaceRules.FuelTankScale(track));
        const float dt = 1f / 30f;
        float t = 0f;
        float offroadTime = 0f;
        int impacts = 0;
        float startS = physics.Proj.S;
        float forwardProgress = 0f;
        float previousS = startS;
        bool leftStart = false;
        float maxT = track.IsEndless ? 2400f : Mathf.Max(track.TargetTimeSeconds * 2.2f, 900f);
        while (t < maxT)
        {
            var input = physics.AutoPilot(0.92f, 1.05f);
            physics.Update(dt, input);
            t += dt;
            forwardProgress += physics.Proj.S - previousS;
            previousS = physics.Proj.S;
            if (physics.Offroad) offroadTime += dt;
            if (physics.ImpactThisFrame) impacts++;
            if (route.Closed)
            {
                if (!leftStart && physics.Proj.S > Mathf.Min(route.Length * 0.2f, 120f)) leftStart = true;
                if (leftStart && physics.Proj.S < Mathf.Min(route.Length * 0.1f, 80f))
                {
                    return new DriveResult
                    {
                        Finished = true,
                        SimSeconds = t,
                        FuelLeft = physics.Fuel,
                        Distance = physics.TotalDistance,
                        OffroadPct = offroadTime / Mathf.Max(dt, t) * 100f,
                        Impacts = impacts,
                        AvgKph = physics.TotalDistance / Mathf.Max(dt, t) * 3.6f,
                    };
                }
            }
            else if (!track.IsEndless && physics.Proj.S >= route.Length - 18.05f)
            {
                // 开放点对点赛段：穿过最后一扇 FINISH 门即完成，无需绕回起点。
                return new DriveResult
                {
                    Finished = true,
                    SimSeconds = t,
                    FuelLeft = physics.Fuel,
                    Distance = physics.TotalDistance,
                    OffroadPct = offroadTime / Mathf.Max(dt, t) * 100f,
                    Impacts = impacts,
                    AvgKph = physics.TotalDistance / Mathf.Max(dt, t) * 3.6f,
                };
            }
            else if (track.IsEndless && (forwardProgress >= route.Length - 1.5f
                                         || physics.Proj.S >= route.Length - 1.5f))
            {
                return new DriveResult
                {
                    Finished = true,
                    SimSeconds = t,
                    FuelLeft = physics.Fuel,
                    Distance = physics.TotalDistance,
                    OffroadPct = offroadTime / Mathf.Max(dt, t) * 100f,
                    Impacts = impacts,
                    AvgKph = physics.TotalDistance / Mathf.Max(dt, t) * 3.6f,
                };
            }
            if (track.IsEndless && physics.FuelEmpty) break;
        }
        return new DriveResult
        {
            Finished = false,
            SimSeconds = t,
            FuelLeft = physics.Fuel,
            Distance = physics.TotalDistance,
            OffroadPct = offroadTime / Mathf.Max(dt, t) * 100f,
            Impacts = impacts,
            AvgKph = physics.TotalDistance / Mathf.Max(dt, t) * 3.6f,
        };
    }

    private static Aabb RouteBounds(TrackRoute route)
    {
        Vector3 min = route.Samples[0].Pos;
        Vector3 max = min;
        foreach (var s in route.Samples)
        {
            min = min.Min(s.Pos);
            max = max.Max(s.Pos);
        }
        return new Aabb(min, max - min);
    }

    /// <summary>用 24m 网格检测非相邻路段是否侵入彼此路宽，防止环线自交。</summary>
    private static float MinNonLocalSeparation(TrackRoute route)
    {
        const float cell = 24f;
        const int arcSkip = 42; // ~84m 弧长以内的相邻采样不算自交
        int n = route.Samples.Length;
        var grid = new Dictionary<(int, int), List<int>>();
        float minDistSq = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            Vector3 p = route.Samples[i].Pos;
            int cx = Mathf.FloorToInt(p.X / cell);
            int cz = Mathf.FloorToInt(p.Z / cell);
            for (int dx = -1; dx <= 1; dx++)
            for (int dz = -1; dz <= 1; dz++)
            {
                if (!grid.TryGetValue((cx + dx, cz + dz), out var bucket)) continue;
                foreach (int j in bucket)
                {
                    int arcGap = Math.Abs(i - j);
                    if (route.Closed) arcGap = Math.Min(arcGap, n - arcGap);
                    if (arcGap <= arcSkip) continue;
                    float distSq = p.DistanceSquaredTo(route.Samples[j].Pos);
                    if (distSq < minDistSq) minDistSq = distSq;
                }
            }
            if (!grid.TryGetValue((cx, cz), out var own)) grid[(cx, cz)] = own = new List<int>();
            own.Add(i);
        }
        return minDistSq < float.MaxValue ? MathF.Sqrt(minDistSq) : 99999f;
    }

    private static void RunCheckpointGateCrowdAudit(Node host, ref int failures)
    {
        foreach (var def in GameData.Tracks)
        {
            var route = new TrackRoute(def);
            ThemeStyle baseStyle = GameData.Style(def.IsEndless ? TrackTheme.Redwood : def.Theme);
            ThemeStyle StyleAt(float s) => def.IsEndless ? GameData.Style(route.ThemeAt(s)) : baseStyle;
            var gateHolder = new Node3D { Name = "SelfTestGates_" + def.Id };
            host.AddChild(gateHolder);
            List<CheckpointGate> gates = CheckpointGateKit.BuildAll(gateHolder, def, route, baseStyle, StyleAt);
            int expectedCount = def.IsEndless ? route.ZoneThemes.Length : 8;
            int minTris = int.MaxValue, maxTris = 0, totalTris = 0, badGates = 0;
            var themes = new HashSet<TrackTheme>();
            bool ok = gates.Count == expectedCount;
            for (int i = 0; i < gates.Count; i++)
            {
                var gate = gates[i];
                var info = gate.Info;
                int idx = Mathf.Clamp(Mathf.RoundToInt(info.S / route.Ds), 0, route.Samples.Length - 1);
                var smp = route.Samples[idx];
                float shoulderY = smp.Pos.Y + 0.035f;
                TrackTheme expectedTheme = def.IsEndless ? route.ThemeAt(info.S) : def.Theme;
                bool spanOk = Mathf.Abs(info.HalfSpan - route.HalfWidthAt(info.S) - (def.IsWorld ? 1.45f : 2.95f)) < .01f;
                bool harbour = def.Id == "hongkong";
                bool collisionOk = info.PostRadius >= (harbour ? .32f : .42f) && info.PostRadius <= 0.62f
                                   && info.PostHeight >= 8f && info.PostHeight <= 12f
                                   && info.ArchClearance >= (harbour ? 5.8f : 7.6f)
                                   && Mathf.Abs(info.CenterLateral) < 0.001f;
                bool baseOk = Mathf.Abs(info.Center.Y - shoulderY) < 0.015f
                              && Mathf.Abs(info.LeftBase.Y - shoulderY) < 0.015f
                              && Mathf.Abs(info.RightBase.Y - shoulderY) < 0.015f
                              && Mathf.Abs((info.LeftBase - info.Center).Length() - info.HalfSpan) < 0.01f
                              && Mathf.Abs((info.RightBase - info.Center).Length() - info.HalfSpan) < 0.01f;
                bool themeOk = info.Theme == expectedTheme && info.Theme != TrackTheme.Endless;
                var titleFront = gate.GetNodeOrNull<Label3D>("GateTitleFront");
                var statusFront = gate.GetNodeOrNull<Label3D>("GateStatusFront");
                string waitingStatus = info.IsStart ? "START · READY" : info.IsFinish ? "FINISH · AHEAD" : "CHECKPOINT · PENDING";
                string passedStatus = info.IsStart ? "START · GO" : info.IsFinish ? "FINISH · COMPLETE" : "CHECKPOINT · PASSED";
                bool finishFlagOk = info.IsFinish == (!def.IsEndless && !route.Closed && i == gates.Count - 1);
                bool finishTitleOk = !info.IsFinish || info.Title.StartsWith("FINISH ·", StringComparison.Ordinal);
                bool chapterTitleOk = !def.IsEndless || i == 0 || def.CheckpointNames.Length == 0
                                      || info.Title.Contains(def.CheckpointNames[i % def.CheckpointNames.Length], StringComparison.Ordinal);
                bool labelsOk = titleFront != null && titleFront.Text == info.Title
                                && statusFront != null && statusFront.Font != null
                                && statusFront.Text.Contains(waitingStatus)
                                && finishFlagOk && finishTitleOk && chapterTitleOk;
                gate.SetPassed(true, false);
                var matA = gate.GetNodeOrNull<MeshInstance3D>(harbour ? "PanelLamps" : "GateLightsA")?.MaterialOverride as StandardMaterial3D;
                bool passOk = gate.Passed && gate.VisualBlend >= 0.999f
                              && statusFront != null && statusFront.Text.Contains(passedStatus)
                              && matA != null && matA.Emission.R > 0.9f && matA.Emission.G > 0.65f && matA.Emission.B < 0.6f;
                if (harbour)
                {
                    int signs = 0;
                    foreach (Node child in gate.GetChildren())
                        if (child is Label3D sign && sign.Font != null && sign.Text.Length > 0) signs++;
                    labelsOk = signs == 4 && gate.HasNode("ReflectivePanels") && gate.HasNode("GantrySteel");
                    passOk = gate.Passed && gate.VisualBlend >= .999f && matA != null;
                }
                gate.SetPassed(false, false);
                bool resetOk = !gate.Passed && gate.VisualBlend <= 0.001f
                               && (harbour || statusFront != null && statusFront.Text.Contains(waitingStatus));
                int meshNodes = CountMeshInstances(gate);
                bool trisOk = gate.TriangleCount == RuntimeAssets.CountTriangles(gate)
                              && gate.TriangleCount >= (harbour ? 10000 : CheckpointGateKit.MinimumTriangles)
                              && gate.TriangleCount <= CheckpointGateKit.TargetMaximumTriangles;
                bool gateOk = spanOk && collisionOk && baseOk && themeOk && labelsOk && passOk && resetOk && meshNodes <= 6 && trisOk;
                if (!gateOk)
                {
                    badGates++;
                    GD.PrintErr($"[ApexSelfTest] GATE_FAIL {def.Id}#{i} span={spanOk} collision={collisionOk} base={baseOk} theme={themeOk} labels={labelsOk} pass={passOk} reset={resetOk} meshNodes={meshNodes} tris={trisOk} title='{titleFront?.Text ?? "null"}' info='{info.Title}' status='{statusFront?.Text ?? "null"}' font={statusFront?.Font != null}");
                }
                ok &= gateOk;
                minTris = Math.Min(minTris, gate.TriangleCount);
                maxTris = Math.Max(maxTris, gate.TriangleCount);
                totalTris += gate.TriangleCount;
                themes.Add(info.Theme);
            }
            bool themeCoverage = !def.IsEndless
                || route.ZoneCount == RaceRules.EndlessChapterCount
                && themes.Count == 3
                && !themes.Contains(TrackTheme.Alpine)
                && themes.Contains(TrackTheme.Redwood)
                && themes.Contains(TrackTheme.Dune)
                && themes.Contains(TrackTheme.City);
            ok &= themeCoverage;
            if (!ok) failures++;
            GD.Print($"[ApexSelfTest] GATE_AUDIT track={def.Id} count={gates.Count}/{expectedCount} minTris={minTris} maxTris={maxTris} " +
                     $"avgTris={(gates.Count > 0 ? totalTris / gates.Count : 0)} themes={themes.Count} bad={badGates} {(ok ? "PASS" : "FAIL")}");
            gateHolder.Free();
        }

        // 保留的 Build(parent, route, style) 入口：升级后的起点 5×10 主看台。
        {
            var def = GameData.Tracks[0];
            var route = new TrackRoute(def);
            ThemeStyle style = GameData.Style(def.Theme);
            var holder = new Node3D { Name = "SelfTestCrowdStart" };
            host.AddChild(holder);
            Node3D root = CrowdSystem.Build(holder, route, style);
            int startHolders = 0;
            bool leftOk = ValidateCrowdGroup(root.GetNodeOrNull<Node3D>("StartCrowd_Left"), route, true, CrowdSystem.StartVisibilityRange, CrowdSystem.StartVisibilityRange, out int leftCount, out string leftDetail);
            bool rightOk = ValidateCrowdGroup(root.GetNodeOrNull<Node3D>("StartCrowd_Right"), route, true, CrowdSystem.StartVisibilityRange, CrowdSystem.StartVisibilityRange, out int rightCount, out string rightDetail);
            startHolders = leftCount + rightCount;
            bool ok = leftOk && rightOk
                      && startHolders >= 80 && startHolders <= 100
                      && CrowdSystem.SpawnedCount == startHolders
                      && CrowdSystem.SpawnedTriangles > 0
                      && CrowdSystem.SpawnedVariants >= 10
                      && root.GetChildCount() >= 2;
            if (!ok) failures++;
            GD.Print($"[ApexSelfTest] CROWD_AUDIT start-only spawned={CrowdSystem.SpawnedCount} variants={CrowdSystem.SpawnedVariants} " +
                     $"tris={CrowdSystem.SpawnedTriangles:N0} left=[{leftDetail}] right=[{rightDetail}] {(ok ? "PASS" : "FAIL")}");
            holder.Free();
        }

        // 无尽 9 章：起点 + 8 座非起点章节门双侧看台与分章观众。
        {
            var def = GameData.Track("endless-horizon");
            var route = new TrackRoute(def);
            ThemeStyle baseStyle = GameData.Style(TrackTheme.Redwood);
            ThemeStyle StyleAt(float s) => GameData.Style(route.ThemeAt(s));
            var holder = new Node3D { Name = "SelfTestCrowdEndless" };
            host.AddChild(holder);
            var gates = CheckpointGateKit.BuildAll(holder, def, route, baseStyle, StyleAt);
            var infos = gates.Select(g => g.Info).ToList();
            Node3D root = CrowdSystem.BuildForGates(holder, route, baseStyle, infos, StyleAt);
            bool allGroupsOk = true;
            int totalHolders = 0;
            int checkpointGroups = 0;
            int checkpointHolders = 0;
            float observedMinRange = float.MaxValue, observedMaxRange = 0f;
            foreach (Node child in root.GetChildren())
            {
                if (child is not Node3D group) continue;
                string name = group.Name.ToString();
                bool isStartGroup = name.StartsWith("StartCrowd_");
                bool isCheckpointGroup = name.StartsWith("CheckpointCrowd_G");
                if (!isStartGroup && !isCheckpointGroup) continue;
                bool groupOk = ValidateCrowdGroup(
                    group,
                    route,
                    isStartGroup,
                    isStartGroup ? CrowdSystem.StartVisibilityRange : 175f,
                    isStartGroup ? CrowdSystem.StartVisibilityRange : 212f,
                    out int holders,
                    out string detail,
                    ref observedMinRange,
                    ref observedMaxRange);
                totalHolders += holders;
                if (isCheckpointGroup)
                {
                    checkpointGroups++;
                    checkpointHolders += holders;
                }
                if (!groupOk)
                {
                    allGroupsOk = false;
                    GD.PrintErr($"[ApexSelfTest] CROWD_GROUP_FAIL {name} holders={holders} {detail}");
                }
            }
            bool countOk = CrowdSystem.SpawnedCount == totalHolders
                           && CrowdSystem.SpawnedCount >= 180
                           && CrowdSystem.SpawnedCount <= 280
                           && CrowdSystem.SpawnedTriangles > 0
                           && CrowdSystem.SpawnedVariants >= 10;
            bool structureOk = checkpointGroups == (route.ZoneThemes.Length - 1) * 2
                               && checkpointHolders >= 100
                               && root.GetChildCount() > checkpointGroups + 2;
            bool ok = allGroupsOk && countOk && structureOk;
            if (!ok) failures++;
            GD.Print($"[ApexSelfTest] CROWD_AUDIT endless gates={infos.Count} checkpointGroups={checkpointGroups} " +
                     $"spawned={CrowdSystem.SpawnedCount} checkpointHolders={checkpointHolders} variants={CrowdSystem.SpawnedVariants} " +
                     $"tris={CrowdSystem.SpawnedTriangles:N0} range=[{observedMinRange:0},{observedMaxRange:0}] " +
                     $"groupsOk={allGroupsOk} countOk={countOk} structureOk={structureOk} {(ok ? "PASS" : "FAIL")}");
            holder.Free();
        }
    }

    private static int CountMeshInstances(Node node)
    {
        int count = node is MeshInstance3D ? 1 : 0;
        foreach (Node child in node.GetChildren()) count += CountMeshInstances(child);
        return count;
    }

    private static bool ValidateCrowdGroup(
        Node3D? group,
        TrackRoute route,
        bool isStart,
        float minRange,
        float maxRange,
        out int holderCount,
        out string summary,
        ref float observedMinRange,
        ref float observedMaxRange)
    {
        holderCount = 0;
        if (group == null)
        {
            summary = "missing-group";
            return false;
        }
        float minLat = float.MaxValue, maxLat = 0f, minDot = 1f;
        float minRelY = float.MaxValue, maxRelY = float.MinValue;
        bool rangeOk = true;
        foreach (Node child in group.GetChildren())
        {
            if (child is not Node3D spectator) continue;
            holderCount++;
            RouteProjection proj = route.Project(spectator.Position);
            float lateral = Mathf.Abs(proj.Lateral);
            minLat = Mathf.Min(minLat, lateral);
            maxLat = Mathf.Max(maxLat, lateral);
            int side = proj.Lateral >= 0f ? 1 : -1;
            Vector3 inward = -proj.Right * side;
            Vector3 look = spectator.Transform.Basis.Z;
            minDot = Mathf.Min(minDot, look.Dot(inward));
            float relY = spectator.Position.Y - proj.RoadY;
            minRelY = Mathf.Min(minRelY, relY);
            maxRelY = Mathf.Max(maxRelY, relY);
            var ranges = new List<float>();
            CollectVisibilityRanges(spectator, ranges);
            if (ranges.Count == 0) rangeOk = false;
            foreach (float range in ranges)
            {
                observedMinRange = Mathf.Min(observedMinRange, range);
                observedMaxRange = Mathf.Max(observedMaxRange, range);
                if (range < minRange - 0.05f || range > maxRange + 0.05f) rangeOk = false;
            }
        }
        float minAllowed = route.HalfWidth + 5.12f;
        float maxAllowed = route.HalfWidth + (isStart ? 11.5f : 9.5f);
        bool heightOk = minRelY >= -0.25f && maxRelY <= 3.2f;
        bool ok = holderCount > 0
                  && minLat >= minAllowed && maxLat <= maxAllowed
                  && minDot >= 0.95f
                  && heightOk
                  && rangeOk;
        summary = $"n={holderCount} lat={minLat:0.00}-{maxLat:0.00} halfW={route.HalfWidth:0.00} dot={minDot:0.000} relY={minRelY:0.00}-{maxRelY:0.00} heightOk={heightOk} rangeOk={rangeOk}";
        return ok;
    }

    private static bool ValidateCrowdGroup(
        Node3D? group,
        TrackRoute route,
        bool isStart,
        float minRange,
        float maxRange,
        out int holderCount,
        out string summary)
    {
        float dummyMin = float.MaxValue, dummyMax = 0f;
        return ValidateCrowdGroup(group, route, isStart, minRange, maxRange, out holderCount, out summary, ref dummyMin, ref dummyMax);
    }

    private static void CollectVisibilityRanges(Node node, List<float> ranges)
    {
        if (node is GeometryInstance3D gi) ranges.Add(gi.VisibilityRangeEnd);
        foreach (Node child in node.GetChildren()) CollectVisibilityRanges(child, ranges);
    }
}
