using Godot;
using System;
using System.Collections.Generic;

namespace ApexOverflowNative;

/// <summary>
/// 每条路线的 AI 适应性参数。只调整决策层（走线、前瞻、氮气窗口、
/// 变线与追近节奏），不修改车辆物理与玩家可调的 AI 极速上限。
/// </summary>
public sealed record AiTrackTuning(
    string TrackId,
    string Label,
    float SpeedScaleDelta,
    float CornerAggressionScale,
    float NitroAggressionDelta,
    float LaneWeaveScale,
    float RubberBandScale,
    float StraightLimitScale,
    float LookAheadScale,
    float ApexScale,
    float OvertakeWindowScale,
    float LaneRateScale,
    float DriftScale,
    string Focus)
{
    public static readonly AiTrackTuning Neutral = new(
        "default", "通用",
        0f, 1f, 0f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f,
        "均衡节奏");

    private static readonly IReadOnlyDictionary<string, AiTrackTuning> Official =
        new Dictionary<string, AiTrackTuning>(StringComparer.OrdinalIgnoreCase)
        {
            ["apex-grand"] = new(
                "apex-grand", "天脊 · 高速大奖赛",
                0.012f, 1.06f, 0.05f, 0.96f, 1.08f, 1.18f, 1.12f, 1.06f, 1.12f, 1.08f, 0.92f,
                "高速走线 · 晚刹长氮气"),
            ["redwood-rally"] = new(
                "redwood-rally", "赤杉 · 雨林拉力",
                0.004f, 1.04f, 0.00f, 0.80f, 1.15f, 0.90f, 0.94f, 1.10f, 1.10f, 1.08f, 1.08f,
                "窄林雨战 · 早刹精走线"),
            ["dune-canyon"] = new(
                "dune-canyon", "落日 · 长弧峡谷",
                0.028f, 1.08f, 0.09f, 1.03f, 1.08f, 1.22f, 1.12f, 1.08f, 1.15f, 1.10f, 1.10f,
                "长弧高转 · 提前放氮"),
            ["neon-metropolis"] = new(
                "neon-metropolis", "云湾 · 都会环线",
                0.014f, 1.05f, 0.05f, 0.86f, 1.08f, 1.04f, 1.04f, 1.08f, 1.18f, 1.16f, 1.02f,
                "宽街精准 · 快变线超车"),
            ["geneva"] = new(
                "geneva", "日内瓦 · 湖岸环线",
                0.006f, 1.03f, 0.01f, 0.72f, 1.08f, 0.89f, 1.10f, 0.86f, 1.10f, 1.06f, 0.90f,
                "湖岸直道 · 连弯提前收油，收窄切弯幅度"),
            ["zurich"] = new(
                "zurich", "苏黎世 · 双河环线",
                0.004f, 1.03f, 0.01f, 0.67f, 1.08f, 0.89f, 1.12f, 0.82f, 1.10f, 1.06f, 0.86f,
                "河岸窄弯 · 提前制动"),
            ["hongkong"] = new(
                "hongkong", "香港 · 维多利亚港",
                0.004f, 1.03f, 0.01f, 0.67f, 1.08f, 0.91f, 1.12f, 0.82f, 1.10f, 1.06f, 0.86f,
                "西九海滨弯提前减速 · 窄街留出转向空间"),
            ["endless-horizon"] = new(
                "endless-horizon", "四象 · 无尽全地形",
                0.016f, 1.06f, 0.05f, 0.98f, 1.15f, 1.14f, 1.10f, 1.06f, 1.12f, 1.08f, 1.00f,
                "全地形切换 · 氮气窗口与抓地节奏自适应"),
        };

    public static readonly string[] OfficialTrackIds =
    {
        "apex-grand", "redwood-rally", "dune-canyon", "neon-metropolis", "endless-horizon", "geneva", "hongkong", "zurich",
    };

    public static AiTrackTuning ForTrack(string? trackId)
    {
        return !string.IsNullOrWhiteSpace(trackId) && Official.TryGetValue(trackId, out AiTrackTuning? tuning)
            ? tuning
            : Neutral;
    }

    public static AiTrackTuning ForDef(TrackDef def)
    {
        if (Official.TryGetValue(def.Id, out AiTrackTuning? tuning))
            return tuning;

        AiTrackTuning themed = def.Theme switch
        {
            TrackTheme.Alpine => ForTrack("apex-grand"),
            TrackTheme.Redwood => ForTrack("redwood-rally"),
            TrackTheme.Dune => ForTrack("dune-canyon"),
            TrackTheme.City or TrackTheme.Endless => ForTrack("neon-metropolis"),
            _ => Neutral,
        };
        if (def.Id != "workshop")
            return themed;

        float widthScale = Mathf.Clamp(def.HalfWidth / 11.5f, 0.84f, 1.08f);
        float lengthBoost = 1f + Mathf.Clamp((def.LengthMeters - 18000f) / 100000f, 0f, 0.06f);
        string themeName = def.Theme switch
        {
            TrackTheme.Alpine => "雪峰",
            TrackTheme.Redwood => "红杉",
            TrackTheme.Dune => "峡谷",
            TrackTheme.City or TrackTheme.Endless => "都会",
            _ => "随机",
        };
        return themed with
        {
            TrackId = $"workshop-{def.Theme.ToString().ToLowerInvariant()}",
            Label = $"工坊 · {themeName}自适应",
            RubberBandScale = themed.RubberBandScale * lengthBoost,
            LaneWeaveScale = themed.LaneWeaveScale * widthScale,
            OvertakeWindowScale = themed.OvertakeWindowScale * Mathf.Lerp(0.96f, 1.06f, Mathf.InverseLerp(10.2f, 12.5f, def.HalfWidth)),
            Focus = $"{themed.Focus} · 随机线形适配",
        };
    }
}
