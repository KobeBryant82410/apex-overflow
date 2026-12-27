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
    float TargetOffset = 0f);

/// <summary>
/// AI 车手之间的纯决策层：只读取相对位置并给出平滑的换线/收油建议，
/// 不修改车辆参数也不传送位置。相同输入始终得到相同输出，便于联机与自检。
/// </summary>
public static class AiTrafficAdvisor
{
    public const string ActionClear = "clear";
    public const string ActionFollow = "follow";
    public const string ActionOvertake = "overtake";
    public const string ActionBlock = "block";

    public static AiTrafficDecision Evaluate(
        AiStrategy strategy,
        float lane,
        float routeLimit,
        float forwardSpeed,
        IReadOnlyList<AiTrafficNeighbor> neighbors,
        float dt,
        AiTrackTuning? tuning = null)
    {
        if (neighbors.Count == 0 || dt <= 0f)
        {
            return new AiTrafficDecision(0f, 1f, ActionClear);
        }

        AiTrackTuning track = tuning ?? AiTrackTuning.Neutral;
        routeLimit = Mathf.Max(2.4f, routeLimit);
        lane = Mathf.Clamp(lane, -routeLimit, routeLimit);
        forwardSpeed = Mathf.Max(0f, forwardSpeed);
        AiTrafficNeighbor? nearestAhead = null;
        AiTrafficNeighbor? nearestBehind = null;
        float aheadGap = float.MaxValue;
        float behindGap = float.MaxValue;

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
            else if (other.DeltaS < -1.5f && other.DeltaS > -18f && lateralGap < 2.1f && -other.DeltaS < behindGap)
            {
                behindGap = -other.DeltaS;
                nearestBehind = other;
            }
        }

        float paceScale = 1f;
        float targetLane = lane;
        string action = ActionClear;
        float desiredGap = 7.5f + forwardSpeed * 0.24f;
        float followGap = 6.0f + forwardSpeed * 0.10f;

        if (nearestAhead.HasValue)
        {
            AiTrafficNeighbor other = nearestAhead.Value;
            float proximity = 1f - Mathf.Clamp((aheadGap - followGap) / Mathf.Max(1f, desiredGap - followGap), 0f, 1f);
            paceScale *= Mathf.Lerp(0.98f, 0.84f, proximity);
            action = ActionFollow;

            float closing = Mathf.Max(0f, forwardSpeed - other.ForwardSpeed);
            float window = Mathf.Min(44f, desiredGap * 1.20f * track.OvertakeWindowScale + closing * 0.85f);
            if (strategy.Id == AiStrategies.Attack && aheadGap < window && closing > 0.25f)
            {
                float side = other.Lateral <= 0f ? 1f : -1f;
                for (int attempt = 0; attempt < 2; attempt++, side = -side)
                {
                    float candidate = other.Lateral + side * 3.15f;
                    if (Mathf.Abs(candidate) > routeLimit || Mathf.Abs(candidate - lane) > 3.6f) continue;
                    bool clear = true;
                    for (int index = 0; index < neighbors.Count; index++)
                    {
                        var nearby = neighbors[index];
                        if (nearby.GridSlot == other.GridSlot) continue;
                        float predicted = nearby.DeltaS + (nearby.ForwardSpeed - forwardSpeed) * 0.8f;
                        if (Mathf.Abs(nearby.Lateral - candidate) < 2.6f &&
                            Mathf.Min(nearby.DeltaS, predicted) < aheadGap + 5f && Mathf.Max(nearby.DeltaS, predicted) > -7f)
                            clear = false;
                    }
                    if (!clear) continue;
                    targetLane = candidate;
                    paceScale = aheadGap < followGap ? 0.96f : 1f;
                    action = ActionOvertake;
                    break;
                }
            }
            else if (strategy.Id == AiStrategies.Defend && aheadGap < desiredGap * 0.85f * track.OvertakeWindowScale)
            {
                float centerSide = other.Lateral <= 0f ? 1f : -1f;
                targetLane = Mathf.Clamp(other.Lateral + centerSide * 1.35f, -routeLimit, routeLimit);
                action = ActionBlock;
            }
            else if (strategy.Id == AiStrategies.Drift && aheadGap < followGap * 1.15f)
            {
                float openSide = other.Lateral <= 0f ? -1f : 1f;
                targetLane = Mathf.Clamp(other.Lateral + openSide * 1.9f, -routeLimit, routeLimit);
                paceScale *= 0.97f;
            }
        }
        else if (nearestBehind.HasValue && strategy.Id == AiStrategies.Defend && behindGap < 10.5f)
        {
            AiTrafficNeighbor other = nearestBehind.Value;
            float blockSide = other.Lateral <= 0f ? 1f : -1f;
            targetLane = Mathf.Clamp(other.Lateral + blockSide * 1.15f, -routeLimit, routeLimit);
            paceScale *= behindGap < 5f ? 1.025f : 1.012f;
            action = ActionBlock;
        }
        else if (nearestBehind.HasValue && strategy.Id == AiStrategies.Attack && behindGap < 8f)
        {
            paceScale *= 1.018f;
        }

        float laneRate = strategy.Id switch
        {
            AiStrategies.Attack => 5.4f,
            AiStrategies.Defend => 3.35f,
            AiStrategies.Drift => 3.45f,
            AiStrategies.Rain => 2.25f,
            _ => 2.55f,
        };
        float maxStep = laneRate * track.LaneRateScale * dt;
        float laneDelta = Mathf.Clamp(targetLane - lane, -maxStep, maxStep);
        paceScale = Mathf.Clamp(paceScale, 0.78f, 1.03f);
        return new AiTrafficDecision(laneDelta, paceScale, action, targetLane - lane);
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
        Check(attack.Action == ActionOvertake && attack.LaneDelta > 0.02f, "attack-overtakes");

        AiTrafficDecision pace = Evaluate(AiStrategies.Get(AiStrategies.Pace), -2.8f, 9f, 36f,
            One(7f, -2.8f, 24f), 0.016f);
        Check(pace.Action == ActionFollow && pace.PaceScale < 0.94f && Mathf.Abs(pace.LaneDelta) < 0.01f, "pace-follows");

        AiTrafficDecision defend = Evaluate(AiStrategies.Get(AiStrategies.Defend), -2.8f, 9f, 36f,
            One(-7f, -2.8f, 38f), 0.016f);
        Check(defend.Action == ActionBlock && defend.PaceScale > 1f && defend.LaneDelta > 0f, "defend-blocks");

        AiTrafficDecision edge = Evaluate(AiStrategies.Get(AiStrategies.Attack), 8.7f, 9f, 42f,
            One(6f, 8.7f, 25f), 0.016f);
        Check(edge.Action == ActionOvertake && edge.LaneDelta < 0f, "edge-reverses-pass");

        AiTrafficDecision tinyStep = Evaluate(AiStrategies.Get(AiStrategies.Rain), -2.8f, 9f, 32f,
            One(8f, -2.8f, 20f), 0.001f);
        Check(Mathf.Abs(tinyStep.LaneDelta) <= 0.00201f, "smooth-output");

        return $"AI_TRAFFIC_PROBE {(failures.Count == 0 ? "PASS" : "FAIL")} failures={failures.Count}" +
               (failures.Count == 0 ? " clear/attack/pace/defend/edge/smooth=ok" : " reasons=" + string.Join(",", failures));
    }
}
