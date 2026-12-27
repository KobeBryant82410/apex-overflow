using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace ApexOverflowNative;

/// <summary>
/// 可复用的 AI 驾驶风格。数值只影响驾驶决策，不篡改车辆物理参数，
/// 因此同一辆车可以在不同策略下呈现不同节奏，而联机/存档数据仍保持一致。
/// </summary>
public sealed class AiStrategy
{
    public string Id { get; }
    public string Name { get; }
    public string Description { get; }
    public float SpeedScale { get; }
    public float CornerAggression { get; }
    public float NitroAggression { get; }
    public float LaneWeave { get; }
    public float DriftChance { get; }
    public float RubberBandStrength { get; }
    public bool PrefersInsideLine { get; }
    public bool SavesFuel { get; }

    internal AiStrategy(string id, string name, string description, float speedScale, float cornerAggression,
        float nitroAggression, float laneWeave, float driftChance, float rubberBandStrength,
        bool prefersInsideLine, bool savesFuel)
    {
        Id = id;
        Name = name;
        Description = description;
        SpeedScale = speedScale;
        CornerAggression = cornerAggression;
        NitroAggression = nitroAggression;
        LaneWeave = laneWeave;
        DriftChance = driftChance;
        RubberBandStrength = rubberBandStrength;
        PrefersInsideLine = prefersInsideLine;
        SavesFuel = savesFuel;
    }

    public AiStrategy AdaptTo(AiTrackTuning tuning)
    {
        return new AiStrategy(
            Id, Name, Description,
            Mathf.Clamp(SpeedScale + tuning.SpeedScaleDelta, 0.88f, 1f),
            Mathf.Clamp(CornerAggression * tuning.CornerAggressionScale, 1.18f, 1.72f),
            Mathf.Clamp(NitroAggression + tuning.NitroAggressionDelta, 0.35f, 1f),
            Mathf.Clamp(LaneWeave * tuning.LaneWeaveScale, 0.06f, 1.85f),
            Mathf.Clamp(DriftChance * tuning.DriftScale, 0f, 1f),
            Mathf.Clamp(RubberBandStrength * tuning.RubberBandScale, 0.025f, 0.15f),
            PrefersInsideLine, SavesFuel);
    }
}

public static class AiStrategies
{
    public const string Pace = "pace";
    public const string Attack = "attack";
    public const string Defend = "defend";
    public const string Drift = "drift";
    public const string Rain = "rain";

    public static readonly string[] Ids = { Pace, Attack, Defend, Drift, Rain };

    private static readonly IReadOnlyDictionary<string, AiStrategy> Catalog =
        new Dictionary<string, AiStrategy>(StringComparer.OrdinalIgnoreCase)
        {
            [Pace] = new(
                Pace, "巡航节奏", "稳定节拍与燃油效率，弯前早收油，氮气只在长直道释放。",
                0.950f, 1.32f, 0.72f, 0.30f, 0f, 0.040f, false, true),
            [Attack] = new(
                Attack, "进攻超车", "更晚刹车、主动变线寻找空档，追近对手时提高氮气使用频率。",
                1.000f, 1.58f, 1.00f, 1.30f, 0f, 0.100f, false, false),
            [Defend] = new(
                Defend, "防守卡位", "占据内侧走线，对手逼近时向道路中心收线并用氮气压住节奏。",
                0.980f, 1.48f, 0.92f, 0.46f, 0f, 0.080f, true, false),
            [Drift] = new(
                Drift, "漂移表演", "在高曲率弯主动摆动车尾并用手刹提高观赏性，出弯依赖漂移充能。",
                0.945f, 1.38f, 0.88f, 1.40f, 1f, 0.065f, false, false),
            [Rain] = new(
                Rain, "稳健雨战", "提前制动与保守出弯，湿滑路况下收窄走线，优先保证完赛。",
                0.905f, 1.24f, 0.66f, 0.18f, 0f, 0.048f, true, true),
        };

    public static AiStrategy Get(string? id)
    {
        if (!string.IsNullOrWhiteSpace(id) && Catalog.TryGetValue(id, out AiStrategy? strategy))
        {
            return strategy;
        }
        return Catalog[Pace];
    }

    public static bool IsKnown(string? id)
    {
        return !string.IsNullOrWhiteSpace(id) && Catalog.ContainsKey(id);
    }

    public static string Normalize(string? id)
    {
        return Get(id).Id;
    }

    public static string DefaultForVehicle(string? vehicleId, int fallbackIndex = 0)
    {
        int index = Array.FindIndex(GameData.Vehicles,
            vehicle => string.Equals(vehicle.Id, vehicleId, StringComparison.Ordinal));
        if (index < 0) index = Math.Max(0, fallbackIndex);
        return Ids[index % Ids.Length];
    }
}

public sealed class AiCompanionProfile
{
    public string DriverName { get; }
    public string VehicleId { get; }
    public string StrategyId { get; }
    public AiStrategy Strategy { get; }
    public int GridSlot { get; }
    public float LaneOffset { get; }

    public AiCompanionProfile(string driverName, string vehicleId, string? strategyId, int gridSlot, float laneOffset)
    {
        DriverName = driverName;
        VehicleId = vehicleId;
        Strategy = AiStrategies.Get(strategyId);
        StrategyId = Strategy.Id;
        GridSlot = Mathf.Max(0, gridSlot);
        LaneOffset = laneOffset;
    }
}

public readonly record struct AiCompanionEntrant(AiCompanionProfile Profile, VehicleDef Vehicle);

/// <summary>
/// 将设置页的 0–3 人数量、逐车策略和当前天气转换成可生成的车手名单。
/// 不创建节点，便于大厅预览、正式比赛和无界面自检共用同一套规则。
/// </summary>
public static class AiCompanionRoster
{
    private static readonly float[] GridLanes = { -2.8f, -5.35f, 5.25f };

    public static IReadOnlyList<AiCompanionEntrant> Build(int count, string? playerVehicleId,
        int weatherVariant = 0, int seed = 0)
    {
        return BuildRoster(Mathf.Clamp(count, 0, PlayerProfile.AiSlotCount), playerVehicleId, weatherVariant, seed, true);
    }

    private static IReadOnlyList<AiCompanionEntrant> BuildRoster(int count, string? playerVehicleId,
        int weatherVariant, int seed, bool useChoices)
    {
        if (count == 0) return Array.Empty<AiCompanionEntrant>();

        string playerId = GameData.Vehicle(playerVehicleId ?? "").Id;
        VehicleDef[] garageDeck = GameData.SelectableVehicles(PlayerProfile.HiddenVehicleUnlocked);
        var choices = new (string Vehicle, string Strategy)[count];
        var reserved = new HashSet<string> { playerId };
        for (int slot = 0; slot < count; slot++)
        {
            choices[slot] = useChoices ? PlayerProfile.AiSlot(slot) : ("", "");
            reserved.Add(choices[slot].Vehicle);
        }
        var candidates = garageDeck.Where(vehicle => !reserved.Contains(vehicle.Id)).ToList();

        var rng = new Random(unchecked(seed * 397 ^ weatherVariant * 7919 ^ 0x41A1));
        for (int i = candidates.Count - 1; i > 0; i--)
        {
            int swap = rng.Next(i + 1);
            (candidates[i], candidates[swap]) = (candidates[swap], candidates[i]);
        }

        int nextRandom = 0;
        var entrants = new List<AiCompanionEntrant>(count);
        for (int slot = 0; slot < count; slot++)
        {
            var choice = choices[slot];
            VehicleDef vehicle = choice.Vehicle.Length > 0 ? GameData.Vehicle(choice.Vehicle) : candidates[nextRandom++];
            string configured = AiStrategies.IsKnown(choice.Strategy) ? choice.Strategy : PlayerProfile.AiStrategyFor(vehicle.Id);
            string strategyId = AiStrategies.IsKnown(configured)
                ? AiStrategies.Normalize(configured)
                : AiStrategies.DefaultForVehicle(vehicle.Id, slot);
            var profile = new AiCompanionProfile(
                $"APEX-{slot + 1:00}", vehicle.Id, strategyId, slot,
                GridLanes[Mathf.Clamp(slot, 0, GridLanes.Length - 1)]);
            entrants.Add(new AiCompanionEntrant(profile, vehicle));
        }
        return entrants;
    }

    public static string Describe(IReadOnlyList<AiCompanionEntrant> roster)
    {
        if (roster.Count == 0) return "AI 陪跑已关闭";
        return string.Join("  ·  ", roster.Select(entry =>
            $"{entry.Profile.DriverName} {entry.Vehicle.ShortName}/{entry.Profile.Strategy.Name}"));
    }

    public static string RunSelfTestProbe()
    {
        var failures = new List<string>();
        void Check(bool condition, string name)
        {
            if (!condition) failures.Add(name);
        }

        try
        {
            string playerId = GameData.Vehicles[0].Id;
            var closed = Build(0, playerId);
            Check(closed.Count == 0, "closed-not-empty");
            for (int count = 1; count <= 3; count++)
            {
                var roster = BuildRoster(count, playerId, 0, 100 + count, false);
                Check(roster.Count == count, $"count-{count}");
                Check(roster.Select(entry => entry.Vehicle.Id).Distinct().Count() == count, $"vehicles-{count}");
                Check(roster.All(entry => entry.Vehicle.Id != playerId), $"player-excluded-{count}");
                Check(roster.All(entry => AiStrategies.IsKnown(entry.Profile.StrategyId)), $"strategy-known-{count}");
                Check(roster.Select(entry => entry.Profile.DriverName).Distinct().Count() == count, $"drivers-{count}");
            }

            var distinct = AiStrategies.Ids.Select(AiStrategies.Get)
                .Select(strategy => $"{strategy.SpeedScale:0.000}/{strategy.CornerAggression:0.000}/{strategy.NitroAggression:0.000}/{strategy.LaneWeave:0.000}/{strategy.DriftChance:0.000}")
                .Distinct().Count();
            Check(distinct == AiStrategies.Ids.Length, "strategies-not-distinct");
            Check(AiStrategies.Get("unknown").Id == AiStrategies.Pace, "unknown-fallback");
        }
        catch (Exception ex)
        {
            failures.Add($"exception:{ex.GetType().Name}");
        }

        return $"AI_ROSTER_PROBE {(failures.Count == 0 ? "PASS" : "FAIL")} failures={failures.Count}" +
               (failures.Count == 0 ? " count=0..3 strategies=5" : " reasons=" + string.Join(",", failures));
    }
}
