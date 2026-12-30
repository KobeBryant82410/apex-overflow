using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace ApexOverflowNative;

/// <summary>
/// 激烈超车强化学习策略：16 维交通/弯道特征 -> 6 个离散动作
/// (Follow 回正推进 / PassLeft 左切 / PassRight 右切 / Surge 尾流提速 / FlatOut 全速 / Apex 高速过弯)。
/// 训练器用真实 VehiclePhysics 仿真跑多核 CEM 策略搜索，优化目标为纯全程平均速度 MeanKph，
/// 不设碰撞/护栏惩罚，策略层也不做碰撞避让拦截；
/// 权重随包保存在 assets/ai/overtake_policy.json 并内置编译常量兜底。
/// </summary>
public sealed partial class AiOvertakePolicy
{
    public const int FeatureCount = 16;
    public const int ActionCount = 6;
    public const int ParamCount = FeatureCount * ActionCount + ActionCount;
    public const int ActionFollowIdx = 0;
    public const int ActionPassLeftIdx = 1;
    public const int ActionPassRightIdx = 2;
    public const int ActionSurgeIdx = 3;
    public const int ActionFlatOutIdx = 4;
    public const int ActionApexIdx = 5;
    public const float PassOffset = 3.6f;
    public const float MaxTrafficOffset = 5.6f;
    public const string PolicyAssetPath = "res://assets/ai/overtake_policy.json";

    private static readonly float[] PriorWeights = BuildPriorWeights();
    private static readonly Lazy<AiOvertakePolicy> LazyShared = new(Load);

    public float[] Weights { get; }
    public bool Trained { get; }

    public static AiOvertakePolicy Shared => LazyShared.Value;

    public AiOvertakePolicy(float[]? weights = null, bool trained = false)
    {
        Weights = weights != null && weights.Length == ParamCount
            ? (float[])weights.Clone()
            : (float[])PriorWeights.Clone();
        Trained = trained;
    }

    public static AiOvertakePolicy Reload()
    {
        return Load();
    }

    private static AiOvertakePolicy Load()
    {
        try
        {
            if (RuntimeAssets.Exists(PolicyAssetPath))
            {
                string json = System.Text.Encoding.UTF8.GetString(RuntimeAssets.GetBytes(PolicyAssetPath)).TrimStart('﻿');
                using JsonDocument doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("weights", out JsonElement array) &&
                    array.ValueKind == JsonValueKind.Array && array.GetArrayLength() == ParamCount)
                {
                    var weights = new float[ParamCount];
                    bool ok = true;
                    int i = 0;
                    foreach (JsonElement item in array.EnumerateArray())
                    {
                        float v = item.GetSingle();
                        if (!float.IsFinite(v)) ok = false;
                        weights[i++] = v;
                    }
                    if (ok) return new AiOvertakePolicy(weights, trained: true);
                }
            }
        }
        catch (Exception ex)
        {
            GD.PushWarning($"[AiOvertakePolicy] load failed, fallback to baked weights: {ex.Message}");
        }
        return BakedTrainedWeights.Length == ParamCount
            ? new AiOvertakePolicy(BakedTrainedWeights, trained: true)
            : new AiOvertakePolicy(null, trained: false);
    }

    public static void SaveWeights(string absolutePath, float[] weights, int rounds, int episodesPerRound,
        float baselineReward, float trainedReward, float baselineSpeedKph = 0f, float trainedSpeedKph = 0f,
        float baselineCornerKph = 0f, float trainedCornerKph = 0f, float baselineCollisions = 0f, float trainedCollisions = 0f)
    {
        string? dir = System.IO.Path.GetDirectoryName(absolutePath);
        if (!string.IsNullOrEmpty(dir)) System.IO.Directory.CreateDirectory(dir);
        var inv = CultureInfo.InvariantCulture;
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("{");
        sb.AppendLine("  \"version\": 2,");
        sb.AppendLine("  \"algorithm\": \"CEM-PolicySearch-SpeedOnly\",");
        sb.AppendLine("  \"objective\": \"mean_speed (MeanKph) only; no collision/rail penalty\",");
        sb.AppendLine($"  \"rounds\": {rounds},");
        sb.AppendLine($"  \"episodesPerRound\": {episodesPerRound},");
        sb.AppendLine($"  \"featureCount\": {FeatureCount},");
        sb.AppendLine($"  \"actionCount\": {ActionCount},");
        sb.AppendLine($"  \"baselineEvalReward\": {baselineReward.ToString("0.###", inv)},");
        sb.AppendLine($"  \"trainedEvalReward\": {trainedReward.ToString("0.###", inv)},");
        sb.AppendLine($"  \"baselineSpeedKph\": {baselineSpeedKph.ToString("0.##", inv)},");
        sb.AppendLine($"  \"trainedSpeedKph\": {trainedSpeedKph.ToString("0.##", inv)},");
        sb.AppendLine($"  \"baselineCornerSpeedKph\": {baselineCornerKph.ToString("0.##", inv)},");
        sb.AppendLine($"  \"trainedCornerSpeedKph\": {trainedCornerKph.ToString("0.##", inv)},");
        sb.AppendLine($"  \"baselineCollisionsPerEpisode\": {baselineCollisions.ToString("0.##", inv)},");
        sb.AppendLine($"  \"trainedCollisionsPerEpisode\": {trainedCollisions.ToString("0.##", inv)},");
        sb.Append("  \"weights\": [");
        for (int i = 0; i < weights.Length; i++)
        {
            if (i > 0) sb.Append(", ");
            sb.Append(weights[i].ToString("0.######", inv));
        }
        sb.AppendLine("]");
        sb.AppendLine("}");
        System.IO.File.WriteAllText(absolutePath, sb.ToString(), new System.Text.UTF8Encoding(false));
    }

    public static AiTrafficNeighbor? FindNearestAhead(float lane, IReadOnlyList<AiTrafficNeighbor> neighbors,
        out float aheadGap)
    {
        AiTrafficNeighbor? nearest = null;
        aheadGap = float.MaxValue;
        for (int i = 0; i < neighbors.Count; i++)
        {
            AiTrafficNeighbor other = neighbors[i];
            if (!float.IsFinite(other.DeltaS) || !float.IsFinite(other.Lateral)) continue;
            if (other.DeltaS > 1.5f && other.DeltaS < 56f &&
                Mathf.Abs(other.Lateral - lane) < 2.85f && other.DeltaS < aheadGap)
            {
                aheadGap = other.DeltaS;
                nearest = other;
            }
        }
        return nearest;
    }

    public static float SideClearance(IReadOnlyList<AiTrafficNeighbor> neighbors, float targetLane, float routeLimit)
    {
        float score = 1f;
        for (int i = 0; i < neighbors.Count; i++)
        {
            AiTrafficNeighbor other = neighbors[i];
            if (Mathf.Abs(other.DeltaS) < 24f && Mathf.Abs(other.Lateral - targetLane) < 2.7f)
                score -= 1.65f * (1f - Mathf.Abs(other.DeltaS) / 24f);
        }
        score -= 0.65f * Mathf.Abs(targetLane - Mathf.Clamp(targetLane, -routeLimit, routeLimit));
        return Mathf.Clamp(score, -1f, 1f);
    }

    public static float[] ExtractFeatures(float lane, float routeLimit, float forwardSpeed,
        IReadOnlyList<AiTrafficNeighbor> neighbors, float curvature, float signedCurvature = 0f)
    {
        routeLimit = Mathf.Max(2.4f, routeLimit);
        lane = Mathf.Clamp(lane, -routeLimit, routeLimit);
        AiTrafficNeighbor? ahead = FindNearestAhead(lane, neighbors, out float aheadGap);
        float gap = ahead.HasValue ? aheadGap : 60f;
        float aheadSpeed = ahead.HasValue ? ahead.Value.ForwardSpeed : forwardSpeed;
        float aheadLateral = ahead.HasValue ? ahead.Value.Lateral : lane;
        float closing = ahead.HasValue ? forwardSpeed - aheadSpeed : 0f;
        float insideDir = Mathf.Abs(signedCurvature) > 0.0008f ? -Mathf.Sign(signedCurvature) : 0f;
        float insideAim = insideDir * routeLimit * 0.52f;
        float lateralLoad = forwardSpeed * forwardSpeed * curvature / (21f * 1.6f * 0.85f);

        float alongside = 0f, nearCount = 0f;
        for (int i = 0; i < neighbors.Count; i++)
        {
            AiTrafficNeighbor n = neighbors[i];
            if (Mathf.Abs(n.DeltaS) < 8f && Mathf.Abs(n.Lateral - lane) < 3.0f) alongside = 1f;
            if (Mathf.Abs(n.DeltaS) < 35f) nearCount += 1f;
        }

        return new[]
        {
            Mathf.Clamp((gap - 18f) / 22f, -1f, 1f),
            Mathf.Clamp(closing / 14f, -1f, 1f),
            Mathf.Clamp(aheadLateral / routeLimit, -1f, 1f),
            SideClearance(neighbors, lane - PassOffset, routeLimit),
            SideClearance(neighbors, lane + PassOffset, routeLimit),
            Mathf.Clamp(lane / routeLimit, -1f, 1f),
            Mathf.Clamp(curvature / 0.012f, 0f, 1f),
            Mathf.Clamp((forwardSpeed - 40f) / 26f, -1f, 1f),
            Mathf.Clamp((aheadLateral - lane) / 3.5f, -1f, 1f),
            Mathf.Clamp(signedCurvature / 0.010f, -1f, 1f),
            Mathf.Clamp(lateralLoad / 1.5f, 0f, 1f),
            alongside,
            Mathf.Clamp(nearCount / 4f, 0f, 1f),
            Mathf.Clamp((insideAim - lane) / routeLimit, -1f, 1f),
            Mathf.Clamp((routeLimit - Mathf.Abs(lane)) / routeLimit, 0f, 1f),
            1f,
        };
    }

    public void Logits(IReadOnlyList<float> features, Span<float> logits)
    {
        float[] w = Weights;
        for (int a = 0; a < ActionCount; a++)
        {
            float sum = w[FeatureCount * ActionCount + a];
            int row = a * FeatureCount;
            for (int f = 0; f < FeatureCount; f++) sum += w[row + f] * features[f];
            logits[a] = Mathf.Clamp(sum, -14f, 14f);
        }
    }

    public int GreedyAction(IReadOnlyList<float> features)
    {
        Span<float> logits = stackalloc float[ActionCount];
        Logits(features, logits);
        int best = 0;
        for (int a = 1; a < ActionCount; a++)
            if (logits[a] > logits[best]) best = a;
        return best;
    }

    public int SelectAction(float lane, IReadOnlyList<AiTrafficNeighbor> neighbors, IReadOnlyList<float> features)
    {
        int best = GreedyAction(features);
        bool blockedClose = false;
        for (int i = 0; i < neighbors.Count; i++)
        {
            AiTrafficNeighbor n = neighbors[i];
            if (n.DeltaS > 2.0f && n.DeltaS < 18f && Mathf.Abs(n.Lateral - lane) < 1.6f)
            {
                blockedClose = true;
                break;
            }
        }
        if (blockedClose && best != ActionPassLeftIdx && best != ActionPassRightIdx)
        {
            Span<float> logits = stackalloc float[ActionCount];
            Logits(features, logits);
            return logits[ActionPassLeftIdx] >= logits[ActionPassRightIdx] ? ActionPassLeftIdx : ActionPassRightIdx;
        }
        return best;
    }

    public AiTrafficDecision Evaluate(float lane, float routeLimit, float forwardSpeed,
        IReadOnlyList<AiTrafficNeighbor> neighbors, float dt, AiTrackTuning track, float curvature = 0f,
        float signedCurvature = 0f)
    {
        float[] features = ExtractFeatures(lane, routeLimit, forwardSpeed, neighbors, curvature, signedCurvature);
        int action = SelectAction(lane, neighbors, features);
        return BuildFromAction(action, lane, routeLimit, forwardSpeed, neighbors, dt, track, curvature, signedCurvature);
    }

    public static float NextTrafficOffset(float currentOffset, AiTrafficDecision decision, float dt)
    {
        float next = decision.Action == AiTrafficAdvisor.ActionFollow
            ? Mathf.MoveToward(currentOffset, 0f, dt * 2.4f)
            : currentOffset + decision.LaneDelta;
        return Mathf.Clamp(next, -MaxTrafficOffset, MaxTrafficOffset);
    }

    public static AiTrafficDecision BuildFromAction(int action, float lane, float routeLimit, float forwardSpeed,
        IReadOnlyList<AiTrafficNeighbor> neighbors, float dt, AiTrackTuning track, float curvature = 0f,
        float signedCurvature = 0f)
    {
        AiTrafficNeighbor? ahead = FindNearestAhead(lane, neighbors, out float aheadGap);
        return BuildDecision(action, lane, routeLimit, forwardSpeed, ahead, aheadGap, dt, track, curvature, signedCurvature);
    }

    private static AiTrafficDecision BuildDecision(int action, float lane, float routeLimit, float forwardSpeed,
        AiTrafficNeighbor? ahead, float aheadGap, float dt, AiTrackTuning track, float curvature, float signedCurvature)
    {
            float laneRate = 5.8f * track.LaneRateScale;
        float maxStep = laneRate * dt;

        if (action == ActionPassLeftIdx || action == ActionPassRightIdx)
        {
            float preferred = action == ActionPassLeftIdx ? -1f : 1f;
            float rawTarget = (ahead.HasValue ? ahead.Value.Lateral : lane) + preferred * PassOffset;
            float targetLane = Mathf.Clamp(rawTarget, -routeLimit, routeLimit);
            // 仅在贴近护栏无路可去时换另一侧（道路边界约束，不做碰撞避让）。
            if (Mathf.Abs(targetLane - lane) < 1.2f)
                targetLane = Mathf.Clamp(lane - preferred * PassOffset, -routeLimit, routeLimit);

            float laneDelta = Mathf.Clamp(targetLane - lane, -maxStep, maxStep);
            float paceScale = ahead.HasValue && aheadGap < 12f ? 1.14f : 1.18f;
            return new AiTrafficDecision(laneDelta, paceScale, AiTrafficAdvisor.ActionOvertake, targetLane - lane, 0.50f, 42f);
        }

        if (action == ActionSurgeIdx)
            return new AiTrafficDecision(0f, 1.15f, AiTrafficAdvisor.ActionSurge, 0f, 0.90f, 52f);

        if (action == ActionFlatOutIdx)
            return new AiTrafficDecision(0f, 1.24f, AiTrafficAdvisor.ActionFlatOut, 0f, 0.24f, 30f);

        if (action == ActionApexIdx)
        {
            float insideDir = Mathf.Abs(signedCurvature) > 0.0008f ? -Mathf.Sign(signedCurvature) : 0f;
            bool cornering = curvature >= 0.0035f && insideDir != 0f;
            float aimLane = cornering ? insideDir * routeLimit * 0.50f : lane;
            float apexRate = 4.4f * track.LaneRateScale;
            float apexDelta = Mathf.Clamp(aimLane - lane, -apexRate * dt, apexRate * dt);
            float paceScale = curvature >= 0.0035f ? 1.15f : 1.08f;
            return new AiTrafficDecision(apexDelta, paceScale, AiTrafficAdvisor.ActionApex, aimLane - lane, 1.18f, 66f);
        }

        return new AiTrafficDecision(0f, 1.10f, AiTrafficAdvisor.ActionFollow, 0f, 0.55f, 34f);
    }

    /// <summary>
    /// 陪跑「激烈超车」专用高速控制器：弯心横向 G 预算与目标极速倍率由策略动作决定，
    /// 绕过通用 AutoPilot 的 0.25 死区油门、0.62 倍保守刹车距离和城市 16 m/s² 横向 G 上限。
    /// 训练器与 RaceOpponent 共用此方法，保证训练/实战 1:1 一致。
    /// </summary>
    public static DriveInput ComputeAttackDrive(VehiclePhysics car, float targetLane,
        AiTrafficDecision decision, AiTrackTuning track, RaceStyle? tuning = null)
    {
        RaceStyle style = tuning ?? RaceStyle.Default;
        TrackRoute route = car.Route;
        float speed = Mathf.Max(1f, car.ForwardSpeed);
        float cornerLatG = decision.CornerLatG > 1f ? decision.CornerLatG : 34f;
        cornerLatG *= style.Corner;
        float horizon = Mathf.Clamp(speed * 1.7f, 55f, 310f);
        float brakeDecel = car.Def.BrakeDecel * 1.05f * style.Brake;
        float desiredTop = car.Def.TopSpeed * car.TopSpeedScale * Mathf.Max(1.05f, decision.PaceScale) * 1.12f;
        float desiredSq = desiredTop * desiredTop;
        for (int i = 0; i <= 24; i++)
        {
            float d = horizon * i / 24f;
            float k = Mathf.Max(0.0008f, route.MaxCurvatureAhead(car.Proj.S + d, 16f, 3));
            float vCorner = Mathf.Sqrt(cornerLatG / k);
            float allowSq = vCorner * vCorner + 2f * brakeDecel * Mathf.Max(0f, d - 8f - speed * 0.20f);
            desiredSq = Mathf.Min(desiredSq, allowSq);
        }
        float desired = Mathf.Sqrt(desiredSq);

        float look = Mathf.Clamp(9f + speed * 0.58f * style.Look, 10f, 48f);
        float targetS = route.Closed ? route.WrapS(car.Proj.S + look)
            : Mathf.Min(car.Proj.S + look, route.Length - 0.5f);
        Vector3 targetPos = route.SamplePosition(targetS);
        Vector3 tangent = route.SampleTangent(targetS);
        Vector3 dir = targetPos + new Vector3(tangent.Z, 0f, -tangent.X) * targetLane - car.Position;
        dir.Y = 0f;
        float desiredYaw = Mathf.Atan2(dir.X, dir.Z);
        float angErr = Mathf.Wrap(desiredYaw - car.Yaw, -Mathf.Pi, Mathf.Pi);
        float steerMax = car.Def.SteerMaxDeg * (Mathf.Pi / 180f);
        float steer = Mathf.Clamp(angErr / (steerMax * 1.15f), -1f, 1f);

        float throttle = 1f, brake = 0f;
        if (speed > desired + 0.8f)
        {
            throttle = 0f;
            brake = Mathf.Clamp((speed - desired) / 6f, 0f, 1f);
        }

        float curveAhead = route.MaxCurvatureAhead(car.Proj.S, Mathf.Clamp(speed * 2.8f, 56f, 240f), 16);
        bool boost = car.NitroReady && speed > 16f && curveAhead <= 0.0036f * track.StraightLimitScale * style.Nitro &&
                     brake == 0f && !car.Offroad && decision.Action != AiTrafficAdvisor.ActionFollow;
        return new DriveInput { Throttle = throttle, Brake = brake, Steer = steer, Boost = boost };
    }

    private static float[] BuildPriorWeights()
    {
        var w = new float[ParamCount];
        void Set(int action, float bias, (int feature, float value)[] entries)
        {
            w[FeatureCount * ActionCount + action] = bias;
            foreach (var (feature, value) in entries) w[action * FeatureCount + feature] = value;
        }
        Set(ActionFollowIdx, -0.4f, new[] { (0, 0.5f), (6, -0.4f), (13, 0.8f) });
        Set(ActionPassLeftIdx, 1.0f, new[] { (0, -0.9f), (1, 0.6f), (3, 1.2f), (4, -0.8f), (8, 0.6f), (11, 0.5f) });
        Set(ActionPassRightIdx, 1.0f, new[] { (0, -0.9f), (1, 0.6f), (4, 1.2f), (3, -0.8f), (8, -0.6f), (11, 0.5f) });
        Set(ActionSurgeIdx, 0.0f, new[] { (1, 1.1f), (0, -0.4f), (11, 0.8f), (6, -0.5f) });
        Set(ActionFlatOutIdx, 0.6f, new[] { (0, 0.5f), (6, -0.6f), (1, -0.4f) });
        Set(ActionApexIdx, 0.2f, new[] { (6, 1.5f), (10, 1.2f), (13, 1.4f), (11, -0.6f), (0, 0.4f) });
        return w;
    }
}
