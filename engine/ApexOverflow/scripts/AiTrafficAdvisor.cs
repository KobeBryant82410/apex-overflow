using Godot;
using System;
using System.Collections.Generic;

namespace ApexOverflowNative;

public readonly record struct AiTrafficNeighbor(
    float DeltaS,
    float Lateral,
    float ForwardSpeed,
    int GridSlot);

public readonly record struct AiTrafficDecision(
    float LaneDelta,
    float PaceScale,
    string Action,
    float TargetOffset = 0f,
    float AggressionDelta = 0f,
    float CornerLatG = 0f);

/// <summary>
/// AI 车手之间的纯决策层：只读取相对位置并给出平滑的换线/收油建议，
/// 不修改车辆参数也不传送位置。相同输入始终得到相同输出，便于联机与自检。
/// </summary>
public static class AiTrafficAdvisor
{
    public const string ActionClear = "clear";
    public const string ActionFollow = "follow";
    public const string ActionOvertake = "overtake";
    public const string ActionSurge = "surge";
    public const string ActionFlatOut = "flatout";
    public const string ActionApex = "apex";

    public static AiTrafficDecision Evaluate(
        AiStrategy strategy,
        float lane,
        float routeLimit,
        float forwardSpeed,
        IReadOnlyList<AiTrafficNeighbor> neighbors,
        float dt,
        AiTrackTuning? tuning = null,
        float curvature = 0f,
        float signedCurvature = 0f)
    {
        AiTrackTuning track = tuning ?? AiTrackTuning.Neutral;
        routeLimit = Mathf.Max(2.4f, routeLimit);
        lane = Mathf.Clamp(lane, -routeLimit, routeLimit);
        forwardSpeed = Mathf.Max(0f, forwardSpeed);

        if (strategy.Id == AiStrategies.Attack)
            return AiOvertakePolicy.Shared.Evaluate(lane, routeLimit, forwardSpeed, neighbors, dt, track, curvature, signedCurvature);

        if (neighbors.Count == 0 || dt <= 0f)
        {
            return new AiTrafficDecision(0f, 1f, ActionClear);
        }

        AiTrafficNeighbor? nearestAhead = null;
        float aheadGap = float.MaxValue;

        for (int i = 0; i < neighbors.Count; i++)
        {
            AiTrafficNeighbor other = neighbors[i];
            if (!float.IsFinite(other.DeltaS) || !float.IsFinite(other.Lateral)) continue;
            float lateralGap = Mathf.Abs(other.Lateral - lane);
            if (other.DeltaS > 1.5f && other.DeltaS < 46f && lateralGap < 2.60f && other.DeltaS < aheadGap)
            {
                aheadGap = other.DeltaS;
                nearestAhead = other;
            }
        }

        float paceScale = 1f;
        float targetLane = lane;
        string action = ActionClear;
        float followGap = 6.0f + forwardSpeed * 0.10f;
        float desiredGap = 7.5f + forwardSpeed * 0.24f;

        if (nearestAhead.HasValue)
        {
            AiTrafficNeighbor other = nearestAhead.Value;
            float proximity = 1f - Mathf.Clamp((aheadGap - followGap) / Mathf.Max(1f, desiredGap - followGap), 0f, 1f);
            paceScale *= Mathf.Lerp(0.98f, 0.84f, proximity);
            action = ActionFollow;
        }

        float maxStep = 2.55f * track.LaneRateScale * dt;
        float laneDelta = Mathf.Clamp(targetLane - lane, -maxStep, maxStep);
        paceScale = Mathf.Clamp(paceScale, 0.78f, 1.03f);
        return new AiTrafficDecision(laneDelta, paceScale, action, targetLane - lane);
    }

    public static float SmoothTrafficOffset(float currentOffset, AiTrafficDecision decision, float lane,
        float dt, IReadOnlyList<AiTrafficNeighbor> neighbors)
    {
        float target = Mathf.Clamp(decision.TargetOffset, -3.6f, 3.6f);
        if (Mathf.Abs(decision.TargetOffset) < 0.001f && currentOffset != 0f)
        {
            float currentLateral = lane + currentOffset;
            foreach (var other in neighbors)
                if (Mathf.Abs(other.DeltaS) < 9f && Mathf.Abs(other.Lateral - currentLateral) < 3.0f)
                {
                    target = currentOffset;
                    break;
                }
        }
        float step = Mathf.Abs(target - currentOffset) < 0.01f
            ? dt * 2.5f
            : Mathf.Max(dt * 1.2f, Mathf.Abs(decision.LaneDelta));
        return Mathf.MoveToward(currentOffset, target, step);
    }

    public static string RunSelfTestProbe()
    {
        var failures = new List<string>();
        void Check(bool condition, string name)
        {
            if (!condition) failures.Add(name);
        }

        static IReadOnlyList<AiTrafficNeighbor> One(float deltaS, float lateral, float speed = 24f)
            => new[] { new AiTrafficNeighbor(deltaS, lateral, speed, 1) };

        AiTrafficDecision clear = Evaluate(AiStrategies.Get(AiStrategies.Pace), -2.8f, 9f, 35f,
            Array.Empty<AiTrafficNeighbor>(), 0.016f);
        Check(Mathf.IsZeroApprox(clear.LaneDelta) && Mathf.IsZeroApprox(clear.PaceScale - 1f), "clear-neutral");

        AiTrafficDecision attack = Evaluate(AiStrategies.Get(AiStrategies.Attack), -2.8f, 9f, 42f,
            One(9f, -2.8f, 25f), 0.016f);
        Check(attack.Action == ActionOvertake && Mathf.Abs(attack.LaneDelta) > 0.02f, "attack-overtakes");

        AiTrafficDecision pace = Evaluate(AiStrategies.Get(AiStrategies.Pace), -2.8f, 9f, 36f,
            One(7f, -2.8f, 24f), 0.016f);
        Check(pace.Action == ActionFollow && pace.PaceScale < 0.94f && Mathf.Abs(pace.LaneDelta) < 0.01f, "pace-follows");

        AiTrafficDecision edge = Evaluate(AiStrategies.Get(AiStrategies.Attack), 8.7f, 9f, 42f,
            One(6f, 8.7f, 25f), 0.016f);
        Check(edge.Action == ActionOvertake && edge.LaneDelta < 0f, "edge-passes-inward");

        AiTrafficDecision tinyStep = Evaluate(AiStrategies.Get(AiStrategies.Pace), -2.8f, 9f, 32f,
            One(8f, -2.8f, 20f), 0.001f);
        Check(Mathf.Abs(tinyStep.LaneDelta) <= 0.00201f, "smooth-output");

        AiTrafficDecision learned = AiOvertakePolicy.Shared.Evaluate(-2.8f, 9f, 42f, One(18f, -2.8f, 25f), 0.016f,
            AiTrackTuning.Neutral, 0f);
        Check(float.IsFinite(learned.PaceScale) && float.IsFinite(learned.LaneDelta), "rl-finite-output");

        return $"AI_TRAFFIC_PROBE {(failures.Count == 0 ? "PASS" : "FAIL")} failures={failures.Count}" +
               (failures.Count == 0 ? " clear/attack/pace/edge/smooth/rl=ok" : " reasons=" + string.Join(",", failures));
    }
}
